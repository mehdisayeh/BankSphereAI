extern alias ai;

using Microsoft.AspNetCore.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.McpServer;
using BankSphere.ServiceDefaults;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace BankSphere.Mcp.IntegrationTests;

public sealed class McpSecurityTests
{
    private static readonly Guid CaseId = Guid.NewGuid();
    private static readonly Guid TransactionId = Guid.NewGuid();
    private static readonly Guid CustomerId = Guid.NewGuid();
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid CreditId = Guid.NewGuid();
    private static readonly string[] Tools =
    [
        "get_case_investigation_status", "get_credit_assessment_summary", "get_customer_risk_profile",
        "get_fraud_case_evidence", "get_transaction_summary", "search_banking_policies"
    ];

    [Fact]
    public async Task OfficialClientDiscoversAndInvokesSixTypedTools()
    {
        var fixture = new Downstream();
        using var app = CreateApp(fixture);
        await using var client = await ConnectAsync(app, "investigator");
        var listed = await client.ListToolsAsync();
        Assert.Equal(Tools, listed.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        foreach (var tool in listed)
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.Equal(JsonValueKind.Object, tool.JsonSchema.ValueKind);
            Assert.NotNull(tool.ProtocolTool.OutputSchema);
        }
        foreach (var tool in Tools)
        {
            Dictionary<string, object?> args = tool switch
            {
                "get_credit_assessment_summary" => new() { ["applicationId"] = CreditId },
                "search_banking_policies" => new() { ["query"] = "enhanced due diligence" },
                "get_customer_risk_profile" => new() { ["caseId"] = CaseId, ["customerId"] = CustomerId },
                _ => new() { ["caseId"] = CaseId }
            };
            var result = await client.CallToolAsync(tool, args);
            Assert.False(result.IsError);
            Assert.Equal(JsonValueKind.Object, result.StructuredContent!.Value.GetProperty("data").ValueKind);
        }
        Assert.Equal(9, fixture.Calls);
    }

    [Theory]
    [InlineData("/mcp")]
    [InlineData("/mcp/")]
    public async Task RejectsAnonymousAndBareBankingBearer(string path)
    {
        using var app = CreateApp(new Downstream());
        using var http = app.CreateClient();
        using var noAuth = await http.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, noAuth.StatusCode);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "investigator");
        using var bankingOnly = await http.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.Unauthorized, bankingOnly.StatusCode);
    }

    [Fact]
    public async Task RateLimitReturnsStructuredRejectionForValidatedSubject()
    {
        using var app = new Fixture(new Downstream(), requestsPerMinute: 1);
        using var http = new HttpClient(new ProofHandler(app.Key, "investigator") { InnerHandler = app.Server.CreateHandler() })
        {
            BaseAddress = app.Server.BaseAddress
        };
        using var first = await http.PostAsJsonAsync("/mcp", new { });
        Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
        using var rejected = await http.PostAsJsonAsync("/mcp", new { });
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        var error = await rejected.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("mcp.rate_limited", error.GetProperty("title").GetString());
        Assert.True(error.GetProperty("correlationId").TryGetGuid(out _));
    }

    [Fact]
    public async Task ProofBindsDelegatedIdentityAndCannotBeReplayed()
    {
        using var app = CreateApp(new Downstream());
        _ = app.Server;
        foreach (var token in new[] { "reader", "investigator", "investigator" })
        {
            using var http = app.CreateClient();
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", app.ReplayProof);
            http.DefaultRequestHeaders.Add(BankingMcpProof.DelegationHeader, token);
            using var response = await http.PostAsync("/mcp", null);
            if (token == "investigator" && !app.ProofUsed)
            {
                app.ProofUsed = true;
                Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            else
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task RejectsInvalidIdsCasesAndUnrelatedCustomersBeforeReadingTheirData()
    {
        var fixture = new Downstream();
        using var app = CreateApp(fixture);
        await using var client = await ConnectAsync(app, "investigator");
        AssertError("invalid_input", await client.CallToolAsync("get_fraud_case_evidence", Case(Guid.Empty)));
        AssertError("forbidden", await client.CallToolAsync("get_transaction_summary", Case(Guid.NewGuid())));
        AssertError("forbidden", await client.CallToolAsync("get_customer_risk_profile",
            new Dictionary<string, object?> { ["caseId"] = CaseId, ["customerId"] = Guid.NewGuid() }));
        AssertError("forbidden", await client.CallToolAsync("get_credit_assessment_summary",
            new Dictionary<string, object?> { ["applicationId"] = Guid.NewGuid() }));
        Assert.Equal(1, fixture.Calls);
    }

    [Fact]
    public async Task ValidBusinessIdentityStillNeedsToolPermission()
    {
        var fixture = new Downstream();
        using var app = CreateApp(fixture);
        await using var client = await ConnectAsync(app, "reader");
        AssertError("forbidden", await client.CallToolAsync("get_fraud_case_evidence", Case(CaseId)));
        Assert.Equal(0, fixture.Calls);
    }

    [Theory]
    [InlineData(true, HttpStatusCode.OK, "timeout")]
    [InlineData(false, HttpStatusCode.InternalServerError, "dependency_unavailable")]
    [InlineData(false, HttpStatusCode.Forbidden, "forbidden")]
    public async Task TranslatesTimeoutFailureAndDownstreamDenial(bool delay, HttpStatusCode status, string code)
    {
        using var app = CreateApp(new Downstream { Delay = delay, Status = status });
        await using var client = await ConnectAsync(app, "investigator");
        AssertError(code, await client.CallToolAsync("get_fraud_case_evidence", Case(CaseId)));
    }

    [Fact]
    public async Task AiConnectorDelegatesCurrentCallerThroughRealMcpTransport()
    {
        using var server = CreateApp(new Downstream());
        using var aiFactory = new WebApplicationFactory<ai::Program>().WithWebHostBuilder(host =>
        {
            host.UseSetting("BankingMcp:ProofKey", Convert.ToBase64String(server.Key));
            host.UseSetting("BankingMcp:Endpoint", "http://localhost/mcp");
            host.ConfigureTestServices(services => services.AddHttpClient("InvestigationMcp")
                .ConfigurePrimaryHttpMessageHandler(server.Server.CreateHandler));
        });
        using var scope = aiFactory.Services.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "investigator")], "test"))
        };
        accessor.HttpContext.Request.Headers.Authorization = "Bearer investigator";
        try
        {
            var connector = scope.ServiceProvider.GetRequiredService<IInvestigationMcp>();
            Assert.Equal(TransactionId, (await connector.TransactionAsync(CaseId, default)).Id);
            Assert.Equal(CustomerId, (await connector.RiskAsync(CaseId, CustomerId, default)).CustomerId);
            Assert.Equal(CaseId, (await connector.EvidenceAsync(CaseId, default)).CaseId);
            Assert.Empty(await connector.SearchAsync("due diligence", default));
            var denied = await Assert.ThrowsAsync<FraudAnalysisException>(() =>
                connector.EvidenceAsync(Guid.NewGuid(), default));
            Assert.Equal(FraudAnalysisFailure.Forbidden, denied.Failure);
        }
        finally { accessor.HttpContext = null; }
    }

    private static Dictionary<string, object?> Case(Guid id) => new() { ["caseId"] = id };

    private static void AssertError(string code, CallToolResult result)
    {
        Assert.True(result.IsError);
        var body = result.StructuredContent!.Value;
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").ValueKind);
        var error = body.GetProperty("error");
        Assert.Equal($"mcp.{code}", error.GetProperty("code").GetString());
        Assert.True(error.GetProperty("correlationId").TryGetGuid(out _));
    }

    private static Task<McpClient> ConnectAsync(Fixture app, string actor)
    {
        var http = new HttpClient(new ProofHandler(app.Key, actor) { InnerHandler = app.Server.CreateHandler() })
        {
            BaseAddress = app.Server.BaseAddress
        };
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, http, ownsHttpClient: true);
        return McpClient.CreateAsync(transport);
    }

    private static Fixture CreateApp(Downstream fixture) => new(fixture);

    private sealed class Fixture(Downstream downstream, int requestsPerMinute = 60) : WebApplicationFactory<Program>
    {
        private static readonly string[] DownstreamClients = ["Cases", "Transactions", "Customers", "Credit", "Knowledge"];

        public byte[] Key { get; } = RandomNumberGenerator.GetBytes(32);
        public string ReplayProof { get; private set; } = "";
        public bool ProofUsed { get; set; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ReplayProof = BankingMcpProof.Create(Key, "investigator", TimeProvider.System.GetUtcNow());
            builder.UseEnvironment("Development").ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["BankingMcp:ProofKey"] = Convert.ToBase64String(Key),
                    ["BankingMcp:Timeout"] = "00:00:00.250",
                    ["BankingMcp:RequestsPerMinute"] = requestsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["BankingMcp:Grants:investigator:Cases:0"] = CaseId.ToString("D"),
                    ["BankingMcp:Grants:investigator:CreditApplications:0"] = CreditId.ToString("D")
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestIdentity>("test", _ => { });
                foreach (var name in DownstreamClients)
                    services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => new DownstreamHandler(downstream));
            });
        }
    }

    private sealed class ProofHandler(byte[] key, string actor) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                BankingMcpProof.Create(key, actor, TimeProvider.System.GetUtcNow()));
            request.Headers.Add(BankingMcpProof.DelegationHeader, actor);
            return base.SendAsync(request, cancellationToken);
        }
    }

    private sealed class TestIdentity(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        private static readonly string[] ReaderPolicies = ["banking-reader"];
        private static readonly string[] InvestigatorPolicies = ["banking-reader", "fraud-reviewer", "credit-officer"];

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var bearer)
                || bearer.Parameter is not ("reader" or "investigator"))
                return Task.FromResult(AuthenticateResult.NoResult());
            var claims = new List<Claim> { new("sub", bearer.Parameter), new("scope", "banking") };
            foreach (var policy in bearer.Parameter == "reader" ? ReaderPolicies : InvestigatorPolicies)
            {
                claims.Add(new("role", policy));
                claims.Add(new("permission", policy));
            }
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(
                new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, "sub", "role")), Scheme.Name)));
        }
    }

    private sealed class Downstream
    {
        public int Calls;
        public bool Delay { get; init; }
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
    }

    private sealed class DownstreamHandler(Downstream fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref fixture.Calls);
            Assert.Equal("investigator", request.Headers.Authorization?.Parameter);
            Assert.False(request.Headers.Contains(BankingMcpProof.DelegationHeader));
            Assert.True(request.Headers.Contains("X-Correlation-ID"));
            if (fixture.Delay)
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            if (fixture.Status != HttpStatusCode.OK)
                return new HttpResponseMessage(fixture.Status);
            object resource = request.RequestUri!.AbsolutePath switch
            {
                var path when path == $"/investigations/{CaseId:D}/mcp-evidence" => new FraudCaseEvidence(CaseId, TransactionId, CustomerId, AccountId, 1, [], []),
                var path when path == $"/investigations/{CaseId:D}/analysis-status" => new CaseStatus(CaseId, "Open", true, DateTimeOffset.UtcNow, 1),
                var path when path == $"/transactions/{TransactionId:D}" => new FraudTransaction(TransactionId, CustomerId, AccountId, 20, "EUR", DateTimeOffset.UtcNow, true),
                var path when path == $"/customers/{CustomerId:D}/fraud-risk" => new FraudCustomerRisk(CustomerId, "Verified", null, "Low", null),
                var path when path == $"/credit-applications/{CreditId:D}/mcp-summary" => new CreditSummary(CreditId, CustomerId, "Submitted", 1000, "EUR", 12),
                "/api/knowledge/search" => Array.Empty<KnowledgeSearchHit>(),
                _ => throw new InvalidOperationException("Unexpected downstream request")
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(resource) };
        }
    }
}
