using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text.Json;
using A2A;
using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Evaluation;
using BankSphere.ServiceDefaults;

namespace BankSphere.A2AHost;

internal sealed partial class ComplianceTasks : IA2ARequestHandler, IDisposable
{
    private readonly CompliancePeerOptions options;
    private readonly IHttpContextAccessor accessor;
    private readonly IHttpClientFactory clients;
    private readonly IHostApplicationLifetime lifetime;
    private readonly TimeProvider clock;
    private readonly ILogger<ComplianceTasks> log;
    private readonly string root;
    private readonly FileStream writerLease;
    private readonly Dictionary<string, CancellationTokenSource> running = new(StringComparer.Ordinal);
    private readonly object gate = new();
    private bool disposed;

    public ComplianceTasks(CompliancePeerOptions options, IHttpContextAccessor accessor, IHttpClientFactory clients,
        IHostApplicationLifetime lifetime, TimeProvider clock, ILogger<ComplianceTasks> log)
    {
        this.options = options;
        this.accessor = accessor;
        this.clients = clients;
        this.lifetime = lifetime;
        this.clock = clock;
        this.log = log;
        root = Path.GetFullPath(options.StateDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BankSphereAI", "compliance-a2a"));
        Directory.CreateDirectory(root);
        writerLease = new FileStream(Path.Combine(root, ".writer"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public Task<SendMessageResponse> SendMessageAsync(SendMessageRequest request, A2ARequestContext? requestContext,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var caller = Caller();
        var input = Parse(request.Message);
        new SecurityAuditScope("a2a.compliance.send", input.ExecutionId, input.CaseId, AgentVersion: "1.0.0").Apply(accessor.HttpContext);
        RequireCase(caller.Subject, input.CaseId);
        var id = input.TaskIdFor(caller.Subject);
        lock (gate)
        {
            var record = Read(id) ?? new StoredTask(id, caller.Subject, input, TaskState.Submitted, clock.GetUtcNow());
            if (record.Request != input)
                throw Error("The execution identifier is already in use.", A2AErrorCode.InvalidParams);
            if (!running.ContainsKey(id) && (record.State is TaskState.Submitted or TaskState.Working
                || record.State == TaskState.Failed && record.Retryable && record.Attempts < 3))
            {
                if (running.Count >= 16)
                    throw Error("Compliance capacity unavailable.", A2AErrorCode.InternalError);
                // Persist before dispatch so loss of the send response never causes an extra logical task.
                record = record with { State = TaskState.Working, Updated = clock.GetUtcNow(), Attempts = record.Attempts + 1, Retryable = false };
                Write(record);
                var work = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
                work.CancelAfter(options.WorkTimeout);
                running.Add(id, work);
                _ = Task.Run(() => ExecuteAsync(record, caller, work), CancellationToken.None);
            }
            return Task.FromResult(new SendMessageResponse { Task = View(record) });
        }
    }

    public Task<AgentTask> GetTaskAsync(GetTaskRequest request, A2ARequestContext? requestContext,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
            return Task.FromResult(View(ReadOwned(request.Id)));
    }

    public Task<AgentTask> CancelTaskAsync(CancelTaskRequest request, A2ARequestContext? requestContext,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StoredTask record;
        lock (gate)
        {
            record = ReadOwned(request.Id);
            if (record.State == TaskState.Canceled)
                return Task.FromResult(View(record));
            if (record.State is not (TaskState.Submitted or TaskState.Working))
                throw Error("The task is already terminal.", A2AErrorCode.TaskNotCancelable);
            record = record with { State = TaskState.Canceled, Updated = clock.GetUtcNow(), Retryable = false };
            Write(record);
            if (running.TryGetValue(record.Id, out var work))
                work.Cancel();
        }
        Audit(log, record.Id, accessor.HttpContext?.TraceIdentifier, "canceled", 0);
        return Task.FromResult(View(record));
    }

    private async Task ExecuteAsync(StoredTask record, PeerCaller caller, CancellationTokenSource work)
    {
        var started = clock.GetTimestamp();
        var state = TaskState.Failed;
        var retry = false;
        ComplianceAssessment? assessment = null;
        var outcome = "dependency_unavailable";
        try
        {
            using var client = clients.CreateClient("policy-knowledge");
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/knowledge/search")
            {
                Content = JsonContent.Create(new KnowledgeQuery(ComplianceAssessmentRequest.PolicyQuery))
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", caller.Delegation);
            request.Headers.Add("X-Correlation-ID", caller.Correlation);
            using var response = await client.SendAsync(request, work.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                outcome = "policy_forbidden";
            else if (response.IsSuccessStatusCode)
            {
                var hits = await response.Content.ReadFromJsonAsync<KnowledgeSearchHit[]>(work.Token)
                    ?? throw new JsonException("Invalid policy results.");
                var citations = hits.Where(PolicyCitationValidator.SafeForContext).Take(3)
                    .Select(hit => new ComplianceCitation(hit.ChunkId, hit.Metadata.DocumentId, hit.Metadata.Version,
                        ComplianceCitation.Hash(hit.Text))).ToArray();
                work.Token.ThrowIfCancellationRequested();
                assessment = new ComplianceAssessment(record.Request.Version, record.Request.ExecutionId, record.Request.CaseId,
                    citations.Length == 0 ? ComplianceDisposition.NeedsManualReview : ComplianceDisposition.ApprovedPolicyEvidenceAvailable, citations);
                state = TaskState.Completed;
                outcome = "completed";
            }
            else
                retry = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout
                    or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
            outcome = "deadline_or_cancellation";
            retry = true;
        }
        catch (HttpRequestException) { retry = true; }
        catch (Exception error) when (error is JsonException or InvalidOperationException or NotSupportedException)
        {
            outcome = "invalid_policy_response";
        }
        finally
        {
            lock (gate)
            {
                running.Remove(record.Id);
                work.Dispose();
                try
                {
                    if (!disposed && !lifetime.ApplicationStopping.IsCancellationRequested && Read(record.Id)?.State == TaskState.Working)
                        Write(record with { State = state, Updated = clock.GetUtcNow(), Assessment = assessment, Retryable = retry });
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
                {
                    outcome = "storage_unavailable";
                }
            }
            Audit(log, record.Id, caller.Correlation, outcome, clock.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    private PeerCaller Caller()
    {
        var http = accessor.HttpContext ?? throw Error("Caller unavailable.", A2AErrorCode.InvalidRequest);
        var subject = http.User.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject) || !AuthenticationHeaderValue.TryParse(http.Request.Headers.Authorization, out var bearer)
            || bearer.Parameter is not { } credential)
            throw Error("Caller unavailable.", A2AErrorCode.InvalidRequest);
        return new PeerCaller(subject, credential, http.TraceIdentifier);
    }

    private StoredTask ReadOwned(string id)
    {
        var caller = Caller();
        var record = Read(id);
        if (record is null || !string.Equals(record.Subject, caller.Subject, StringComparison.Ordinal))
        {
            new SecurityAuditScope("a2a.task_scope", null, null, Outcome: "denied").Apply(accessor.HttpContext);
            throw Error("Task not found.", A2AErrorCode.TaskNotFound);
        }
        new SecurityAuditScope("a2a.compliance.task", record.Request.ExecutionId, record.Request.CaseId, AgentVersion: "1.0.0").Apply(accessor.HttpContext);
        RequireCase(caller.Subject, record.Request.CaseId);
        return record;
    }

    private void RequireCase(string subject, Guid caseId)
    {
        if (!options.CasesBySubject.TryGetValue(subject, out var cases) || !cases.Contains(caseId))
        {
            new SecurityAuditScope("a2a.case_scope", null, caseId, AgentVersion: "1.0.0", Outcome: "denied").Apply(accessor.HttpContext);
            throw Error("Task not found.", A2AErrorCode.TaskNotFound);
        }
    }

    private static ComplianceAssessmentRequest Parse(Message message)
    {
        try
        {
            if (message.Role == Role.User && message.TaskId is null && message.ContextId is null
                && message.Parts is [{ Data: { } data }]
                && data.Deserialize<ComplianceAssessmentRequest>(JsonSerializerOptions.Web) is { } input && input.IsValid()
                && string.Equals(message.MessageId, input.ExecutionId.ToString("N"), StringComparison.Ordinal))
                return input;
        }
        catch (JsonException) { }
        throw Error("Invalid compliance request.", A2AErrorCode.InvalidParams);
    }

    private StoredTask? Read(string id)
    {
        if (id.Length != 64 || id.Any(ch => !char.IsAsciiHexDigitUpper(ch)))
            return null;
        try
        {
            return JsonSerializer.Deserialize<StoredTask>(File.ReadAllBytes(Path.Combine(root, id + ".json")), JsonSerializerOptions.Web)
                ?? throw new JsonException("Invalid compliance task.");
        }
        catch (FileNotFoundException) { return null; }
    }

    private void Write(StoredTask record)
    {
        var file = Path.Combine(root, record.Id + ".json");
        var temporary = Path.Combine(root, record.Id + ".tmp");
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            JsonSerializer.Serialize(stream, record, JsonSerializerOptions.Web);
        File.Move(temporary, file, overwrite: true);
    }

    private static AgentTask View(StoredTask task) => new()
    {
        Id = task.Id,
        ContextId = task.Request.ExecutionId.ToString("N"),
        Status = new A2A.TaskStatus { State = task.State, Timestamp = task.Updated },
        Metadata = new Dictionary<string, JsonElement> { ["retryable"] = JsonSerializer.SerializeToElement(task.Retryable && task.Attempts < 3) },
        Artifacts = task.Assessment is null ? [] :
        [
            new Artifact { ArtifactId = task.Request.ExecutionId.ToString("N"), Name = ComplianceAssessmentRequest.Skill,
                Parts = [Part.FromData(JsonSerializer.SerializeToElement(task.Assessment, JsonSerializerOptions.Web))] }
        ]
    };

    private static A2AException Error(string message, A2AErrorCode code) => new(message, code);

    private static A2AException Unsupported() => Error("Operation not supported.", A2AErrorCode.UnsupportedOperation);

    public IAsyncEnumerable<StreamResponse> SendStreamingMessageAsync(SendMessageRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task<ListTasksResponse> ListTasksAsync(ListTasksRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public IAsyncEnumerable<StreamResponse> SubscribeToTaskAsync(SubscribeToTaskRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task<TaskPushNotificationConfig> CreateTaskPushNotificationConfigAsync(TaskPushNotificationConfig config, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task<TaskPushNotificationConfig> GetTaskPushNotificationConfigAsync(GetTaskPushNotificationConfigRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task<ListTaskPushNotificationConfigsResponse> ListTaskPushNotificationConfigsAsync(ListTaskPushNotificationConfigsRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task DeleteTaskPushNotificationConfigAsync(DeleteTaskPushNotificationConfigRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();
    public Task<AgentCard> GetExtendedAgentCardAsync(GetExtendedAgentCardRequest request, A2ARequestContext? requestContext, CancellationToken cancellationToken = default) => throw Unsupported();

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            writerLease.Dispose();
        }
    }

    [LoggerMessage(EventId = 920, Level = LogLevel.Information,
        Message = "Compliance A2A task {TaskId} correlation {CorrelationId} outcome {Outcome} duration {DurationMs} ms")]
    private static partial void Audit(ILogger logger, string taskId, string? correlationId, string outcome, double durationMs);

    private sealed record PeerCaller(string Subject, string Delegation, string Correlation);
    private sealed record StoredTask(string Id, string Subject, ComplianceAssessmentRequest Request, TaskState State,
        DateTimeOffset Updated, ComplianceAssessment? Assessment = null, bool Retryable = false, int Attempts = 0);
}
