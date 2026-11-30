using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using A2A;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.ServiceDefaults;

namespace BankSphere.AI.Api;

internal sealed partial class ComplianceA2AClient(IHttpClientFactory clients, Uri endpoint, TimeSpan timeout,
    ILogger<ComplianceA2AClient> logger, IHttpContextAccessor accessor) : IComplianceAgentPeer
{
    internal const string ClientName = "compliance-a2a";
    private const string Audience = "banksphere-compliance-a2a:v1";

    public static void Register(WebApplicationBuilder builder)
    {
        var endpointValue = builder.Configuration["BankingA2A:Endpoint"];
        var key = BankingMcpProof.ReadKey(builder.Configuration["BankingA2A:ProofKey"]);
        if (key is null && string.IsNullOrWhiteSpace(endpointValue))
            return;
        var timeout = builder.Configuration.GetValue("BankingA2A:Timeout", TimeSpan.FromSeconds(30));
        if (key is null || !Uri.TryCreate(endpointValue, UriKind.Absolute, out var endpoint)
            || (endpoint.Scheme != "https" && !(builder.Environment.IsDevelopment() && endpoint.Scheme == "http"))
            || endpoint.AbsolutePath != "/a2a" || endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0
            || endpoint.Fragment.Length != 0 || timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(1))
            throw new InvalidOperationException("Invalid outbound Compliance A2A configuration.");

        builder.Services.AddHttpClient(ClientName, client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.MaxResponseContentBufferSize = 128 * 1024;
        })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .AddHttpMessageHandler(provider => new PeerProof(provider.GetRequiredService<IHttpContextAccessor>(),
                provider.GetRequiredService<TimeProvider>(), key)).RemoveAllLoggers();
        builder.Services.AddScoped<IComplianceAgentPeer>(provider => new ComplianceA2AClient(
            provider.GetRequiredService<IHttpClientFactory>(), endpoint, timeout, provider.GetRequiredService<ILogger<ComplianceA2AClient>>(), provider.GetRequiredService<IHttpContextAccessor>()));
    }

    public async Task<ComplianceAssessment> AssessAsync(ComplianceAssessmentRequest input, CancellationToken token)
    {
        if (!input.IsValid())
            throw Failure(400, "workflow.a2a_invalid_request");
        var subject = accessor.HttpContext?.User.FindFirstValue("sub");
        if (string.IsNullOrEmpty(subject))
            throw Failure(403, "workflow.a2a_forbidden");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        using var http = clients.CreateClient(ClientName);
        var resolver = new A2ACardResolver(new Uri(endpoint, "/"), http);
        string? taskId = null;
        using var client = new A2AClient(endpoint, http);
        try
        {
            var card = await RetryAsync(ct => resolver.GetAgentCardAsync(cancellationToken: ct), deadline.Token);
            if (card.Version != "1.0.0" || card.Skills?.Any(skill => skill?.Id == ComplianceAssessmentRequest.Skill) != true
                || card.SupportedInterfaces?.Any(item => item is { ProtocolBinding: "JSONRPC", ProtocolVersion: "1.0" }
                    && Uri.TryCreate(item.Url, UriKind.Absolute, out var advertised) && advertised == endpoint) != true)
                throw Failure(502, "workflow.a2a_invalid_agent_card");

            var contextId = input.ExecutionId.ToString("N");
            var send = new SendMessageRequest
            {
                Message = new Message { MessageId = contextId, Role = Role.User,
                    Parts = [Part.FromData(JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web))] },
                Configuration = new SendMessageConfiguration { ReturnImmediately = true }
            };
            taskId = input.TaskIdFor(subject);
            var task = await SubmitAsync();
            if (ValidateTask(task, contextId) != taskId)
                throw Failure(502, "workflow.a2a_invalid_task");
            var waitCount = 0;
            var recoveries = 0;
            while (task.Status.State != TaskState.Completed)
            {
                if (task.Status.State == TaskState.Canceled)
                    throw Failure(409, "workflow.a2a_canceled");
                var failed = task.Status.State == TaskState.Failed;
                if (failed && (recoveries >= 2 || task.Metadata?.TryGetValue("retryable", out var retry) != true
                    || retry.ValueKind != JsonValueKind.True))
                    throw Failure(503, "workflow.a2a_assessment_unavailable");
                if (!failed && task.Status.State is not (TaskState.Submitted or TaskState.Working))
                    throw Failure(502, "workflow.a2a_invalid_task");
                await Task.Delay(failed ? TimeSpan.FromMilliseconds(400) : TimeSpan.FromMilliseconds(250), deadline.Token);
                if (failed)
                    recoveries++;
                // Periodic idempotent sends recover a persisted working task after a peer restart.
                task = failed || ++waitCount % 12 == 0
                    ? await SubmitAsync()
                    : await RetryAsync(ct => client.GetTaskAsync(new GetTaskRequest { Id = taskId }, ct), deadline.Token);
                if (ValidateTask(task, contextId) != taskId)
                    throw Failure(502, "workflow.a2a_invalid_task");
            }

            var result = ReadArtifact(task, input);
            Audit(logger, input.ExecutionId, taskId, "schema_validated");
            return result;

            async Task<AgentTask> SubmitAsync() => (await RetryAsync(ct => client.SendMessageAsync(send, ct), deadline.Token)).Task
                ?? throw Failure(502, "workflow.a2a_invalid_task");
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            if (taskId is not null)
                await TryCancelAsync(client, taskId);
            Audit(logger, input.ExecutionId, taskId, token.IsCancellationRequested ? "cancelled" : "timeout");
            token.ThrowIfCancellationRequested();
            throw Failure(504, "workflow.a2a_timeout");
        }
        catch (Exception error) when (error is HttpRequestException or A2AException or JsonException)
        {
            var failure = TransportError(error) is { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                || error is A2AException { ErrorCode: A2AErrorCode.TaskNotFound }
                ? Failure(403, "workflow.a2a_forbidden") : Failure(503, "workflow.a2a_unavailable");
            Audit(logger, input.ExecutionId, taskId, failure.Code);
            throw failure;
        }
        catch (InvestigationWorkflowException error)
        {
            Audit(logger, input.ExecutionId, taskId, error.Code);
            throw;
        }
    }

    internal static ComplianceAssessment ReadArtifact(AgentTask task, ComplianceAssessmentRequest input)
    {
        if (task.Artifacts is not [{ Name: ComplianceAssessmentRequest.Skill, Parts: [{ Data: { } data }] } artifact]
            || artifact.ArtifactId != input.ExecutionId.ToString("N"))
            throw Failure(502, "workflow.a2a_invalid_artifact");
        try
        {
            if (data.GetRawText().Length > 8192 || data.Deserialize<ComplianceAssessment>(JsonSerializerOptions.Web) is not { } output
                || output.Version != input.Version || output.ExecutionId != input.ExecutionId || output.CaseId != input.CaseId
                || !Enum.IsDefined(output.Disposition) || output.Citations is not { Count: <= 3 }
                || (output.Citations.Count == 0) != (output.Disposition == ComplianceDisposition.NeedsManualReview)
                || output.Citations.Any(item => item is null || item.ChunkId == Guid.Empty || item.DocumentId == Guid.Empty
                    || item.Version is not { Length: >= 1 and <= 40 } || item.ContentHash is not { Length: 64 }
                    || !item.ContentHash.All(char.IsAsciiHexDigitUpper))
                || output.Citations.Select(item => item.ChunkId).Distinct().Count() != output.Citations.Count)
                throw Failure(502, "workflow.a2a_invalid_artifact");
            return output;
        }
        catch (JsonException) { throw Failure(502, "workflow.a2a_invalid_artifact"); }
    }

    private static string ValidateTask(AgentTask task, string contextId) =>
        task.Id is { Length: 64 } && task.Id.All(char.IsAsciiHexDigitUpper) && task.ContextId == contextId && task.Status is not null
            ? task.Id : throw Failure(502, "workflow.a2a_invalid_task");

    private static async Task<T> RetryAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken token)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { return await operation(token); }
            catch (Exception error) when (attempt < 2 && TransportError(error) is { StatusCode: null or HttpStatusCode.RequestTimeout
                or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout })
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * (attempt + 1)), token);
            }
        }
    }

    private static HttpRequestException? TransportError(Exception error) => error switch
    {
        HttpRequestException transport => transport,
        A2AException { InnerException: HttpRequestException transport } => transport,
        _ => null
    };

    private static async Task TryCancelAsync(A2AClient client, string task)
    {
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await client.CancelTaskAsync(new CancelTaskRequest { Id = task }, cleanup.Token); }
        catch (Exception error) when (error is HttpRequestException or A2AException or OperationCanceledException or JsonException) { }
    }

    private static InvestigationWorkflowException Failure(int status, string code) => new(status, code);

    [LoggerMessage(EventId = 921, Level = LogLevel.Information,
        Message = "Compliance peer execution {ExecutionId} task {TaskId} artifact outcome {Outcome}")]
    private static partial void Audit(ILogger logger, Guid executionId, string? taskId, string outcome);

    private sealed class PeerProof(IHttpContextAccessor accessor, TimeProvider clock, byte[] key) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                var http = accessor.HttpContext;
                if (http?.User.Identity?.IsAuthenticated != true
                    || !AuthenticationHeaderValue.TryParse(http.Request.Headers.Authorization, out var auth)
                    || !auth.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || auth.Parameter is not { } token)
                    throw Failure(403, "workflow.a2a_forbidden");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                    BankingMcpProof.Create(key, token, clock.GetUtcNow(), Audience));
                request.Headers.Add(BankingMcpProof.DelegationHeader, token);
                request.Headers.Add("X-Correlation-ID", http.TraceIdentifier);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
                return response;
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException("Compliance peer request failed.", null, status);
        }
    }
}
