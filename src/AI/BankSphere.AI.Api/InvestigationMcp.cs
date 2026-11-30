using System.Net.Http.Headers;
using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.ServiceDefaults;
using ModelContextProtocol;
using ModelContextProtocol.Client;

namespace BankSphere.AI.Api;

internal sealed class InvestigationMcp(IHttpClientFactory clients, Uri endpoint) : IInvestigationMcp
{
    public static void Register(WebApplicationBuilder builder)
    {
        var key = BankingMcpProof.ReadKey(builder.Configuration["BankingMcp:ProofKey"]);
        var address = builder.Configuration["BankingMcp:Endpoint"];
        if (key is null && string.IsNullOrWhiteSpace(address))
            return;
        if (key is null || !Uri.TryCreate(address, UriKind.Absolute, out var endpoint)
            || (!builder.Environment.IsDevelopment() && endpoint.Scheme != "https")
            || endpoint.Scheme is not ("http" or "https") || endpoint.AbsolutePath != "/mcp"
            || endpoint.UserInfo.Length != 0 || endpoint.Query.Length != 0 || endpoint.Fragment.Length != 0)
            throw new InvalidOperationException("A valid MCP endpoint and service proof key are required.");
        builder.Services.AddHttpClient(nameof(InvestigationMcp), client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .AddHttpMessageHandler(services => new ScopedDelegation(services.GetRequiredService<IHttpContextAccessor>(),
                services.GetRequiredService<TimeProvider>(), key))
            .RemoveAllLoggers();
        builder.Services.AddScoped<IInvestigationMcp>(services => new InvestigationMcp(
            services.GetRequiredService<IHttpClientFactory>(), endpoint));
    }

    public Task<FraudTransaction> TransactionAsync(Guid caseId, CancellationToken token) =>
        ReadAsync<FraudTransaction>("get_transaction_summary", new Dictionary<string, object?> { ["caseId"] = caseId }, token);

    public Task<FraudCustomerRisk> RiskAsync(Guid caseId, Guid customerId, CancellationToken token) =>
        ReadAsync<FraudCustomerRisk>("get_customer_risk_profile",
            new Dictionary<string, object?> { ["caseId"] = caseId, ["customerId"] = customerId }, token);

    public Task<FraudCaseEvidence> EvidenceAsync(Guid caseId, CancellationToken token) =>
        ReadAsync<FraudCaseEvidence>("get_fraud_case_evidence", new Dictionary<string, object?> { ["caseId"] = caseId }, token);

    public async Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(string query, CancellationToken token) =>
        (await ReadAsync<PolicyMatches>("search_banking_policies", new Dictionary<string, object?> { ["query"] = query }, token)).Matches;

    private async Task<T> ReadAsync<T>(string tool, Dictionary<string, object?> arguments, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        using var http = clients.CreateClient(nameof(InvestigationMcp));
        try
        {
            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = endpoint,
                TransportMode = HttpTransportMode.StreamableHttp
            }, http);
            await using var session = await McpClient.CreateAsync(transport, cancellationToken: deadline.Token);
            var response = await session.CallToolAsync(tool, arguments, cancellationToken: deadline.Token);
            if (response.StructuredContent is not { } content)
                throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
            if (response.IsError == true)
            {
                var error = content.GetProperty("error").GetProperty("code").GetString();
                throw new FraudAnalysisException(error == "mcp.forbidden" ? FraudAnalysisFailure.Forbidden : FraudAnalysisFailure.SourceUnavailable);
            }
            return content.GetProperty("data").Deserialize<T>(JsonSerializerOptions.Web)
                ?? throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
        }
        catch (Exception error) when (!token.IsCancellationRequested && error is McpException or HttpRequestException
            or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new FraudAnalysisException(FraudAnalysisFailure.SourceUnavailable);
        }
    }

    private sealed record PolicyMatches(IReadOnlyList<KnowledgeSearchHit> Matches);

    private sealed class ScopedDelegation(IHttpContextAccessor accessor, TimeProvider clock, byte[] key) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var current = accessor.HttpContext;
            if (current?.User.Identity?.IsAuthenticated != true
                || !AuthenticationHeaderValue.TryParse(current.Request.Headers.Authorization, out var bearer)
                || !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) || bearer.Parameter is not { } token)
                throw new FraudAnalysisException(FraudAnalysisFailure.Forbidden);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", BankingMcpProof.Create(key, token, clock.GetUtcNow()));
            request.Headers.Add(BankingMcpProof.DelegationHeader, token);
            request.Headers.Add("X-Correlation-ID", current.TraceIdentifier);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
