using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace BankSphere.Gateway.IntegrationTests;

public sealed class GatewayTests(GatewayFixture fixture) : IClassFixture<GatewayFixture>
{
    private const string Id = "a7e67b70-f87b-4c0a-898a-694a2d5eb717";

    [Theory]
    [InlineData("identity", "/.well-known/jwks", null)]
    [InlineData("customers", "/customers/" + Id, "banking-reader")]
    [InlineData("customers", "/customers?search=Synthetic%20Identity&pageNumber=2&sort=name", "banking-reader")]
    [InlineData("accounts", "/accounts/" + Id + "/balance", "banking-reader")]
    [InlineData("accounts", "/accounts/" + Id + "/lifecycle-history", "banking-reader")]
    [InlineData("customers", "/reference-data/customers", "banking-reader")]
    [InlineData("accounts", "/reference-data/accounts", "banking-reader")]
    [InlineData("transactions", "/reference-data/transactions", "banking-reader")]
    [InlineData("fraudinvestigation", "/reference-data/fraudinvestigation", "fraud-reviewer")]
    [InlineData("creditassessment", "/reference-data/creditassessment", "credit-officer")]
    [InlineData("compliance", "/reference-data/compliance", "compliance-officer")]
    [InlineData("accounts", "/accounts/" + Id, "banking-reader")]
    [InlineData("accounts", "/accounts?currency=EUR&pageNumber=2", "banking-reader")]
    [InlineData("accounts", "/customers/" + Id + "/accounts?sort=status&descending=true", "banking-reader")]
    [InlineData("transactions", "/transactions?search=synthetic&pageSize=1", "banking-reader")]
    [InlineData("transactions", "/customers/" + Id + "/transactions?sort=amount", "banking-reader")]
    [InlineData("transactions", "/accounts/" + Id + "/transactions?pageNumber=2&sort=date", "banking-reader")]
    [InlineData("fraudinvestigation", "/investigations?status=AwaitingHumanReview&sort=priority&pageSize=1", "banking-reader")]
    [InlineData("fraudinvestigation", "/transactions/" + Id + "/investigations?search=FRD", "banking-reader")]
    [InlineData("fraudinvestigation", "/investigations/" + Id, "banking-reader")]
    [InlineData("fraudinvestigation", "/investigations/" + Id + "/timeline?pageSize=1", "banking-reader")]
    [InlineData("creditassessment", "/credit-applications/" + Id, "credit-officer")]
    [InlineData("compliance", "/compliance-cases/" + Id, "compliance-officer")]
    [InlineData("compliance", "/compliance-cases?status=UnderReview&sort=dueDate&pageSize=1", "compliance-officer")]
    [InlineData("compliance", "/customers/" + Id + "/compliance-cases?search=CMP", "compliance-officer")]
    [InlineData("creditassessment", "/credit-applications?status=Submitted&sort=amount&pageSize=1", "banking-reader")]
    [InlineData("creditassessment", "/customers/" + Id + "/credit-applications?search=CRD", "banking-reader")]
    [InlineData("creditassessment", "/credit-applications/" + Id + "/status", "banking-reader")]
    [InlineData("ai", "/api/ai?probe=1", null)]
    [InlineData("customers", "/operations/dashboard/customers?interval=week", "banking-reader")]
    [InlineData("accounts", "/operations/dashboard/accounts", "banking-reader")]
    [InlineData("transactions", "/operations/dashboard/transactions", "banking-reader")]
    [InlineData("transactions", "/operations/dashboard/monitoring", "fraud-reviewer")]
    [InlineData("transactions", "/monitoring/alerts?pageSize=1", "fraud-reviewer")]
    [InlineData("transactions", "/monitoring/alerts/" + Id, "fraud-reviewer")]
    [InlineData("fraudinvestigation", "/operations/dashboard/fraud", "fraud-reviewer")]
    [InlineData("creditassessment", "/operations/dashboard/credit", "credit-officer")]
    [InlineData("compliance", "/operations/dashboard/compliance", "compliance-officer")]
    [InlineData("ai", "/operations/dashboard/ai", "fraud-reviewer")]
    [InlineData("customers", "/operations/audit/customers?limit=2", "banking-reader")]
    [InlineData("accounts", "/operations/audit/accounts?limit=2", "banking-reader")]
    [InlineData("transactions", "/operations/audit/transactions?limit=2", "banking-reader")]
    [InlineData("fraudinvestigation", "/operations/audit/fraud?limit=2", "banking-reader")]
    [InlineData("creditassessment", "/operations/audit/credit?limit=2", "credit-officer")]
    [InlineData("compliance", "/operations/audit/compliance?limit=2", "compliance-officer")]
    [InlineData("ai", "/operations/audit/ai-approvals?limit=2", "fraud-reviewer")]
    [InlineData("identity", "/identity/administration/capabilities", "banking-reader")]
    public async Task RoutesReachTheExpectedService(string service, string path, string? role)
    {
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is not null)
        {
            var supplementaryRole = role == "fraud-reviewer" && !path.StartsWith("/reference-data/", StringComparison.Ordinal)
                ? "banking-reader" : null;
            request.Headers.Authorization = new("Bearer", fixture.Token(role, additionalRole: supplementaryRole));
        }
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var echo = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(fixture.Ports[service], echo.GetProperty("port").GetInt32());
        Assert.Equal(path.StartsWith("/api/ai?", StringComparison.Ordinal) ? "/" : path.Split('?')[0], echo.GetProperty("path").GetString());
        Assert.Equal(path.Contains('?') ? path[path.IndexOf('?')..] : "", echo.GetProperty("query").GetString());
        Assert.Equal(role is not null, echo.GetProperty("bearer").GetBoolean());
    }

    [Theory]
    [InlineData("accounts", "/accounts/" + Id + "/activation", "banking-operator")]
    [InlineData("accounts", "/accounts/" + Id + "/freeze", "compliance-officer")]
    [InlineData("fraudinvestigation", "/investigations/" + Id + "/reopening", "banking-operator")]
    [InlineData("creditassessment", "/credit-applications/" + Id + "/decisions", "credit-officer")]
    [InlineData("creditassessment", "/credit-applications/" + Id + "/resubmission", "banking-operator")]
    [InlineData("compliance", "/compliance-cases/" + Id + "/screenings", "compliance-officer")]
    public async Task OperationalCommandRoutesRequireTheirSpecificPolicy(string service, string path, string role)
    {
        using var client = fixture.Client();
        var body = new { expectedVersion = 3 };
        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-reader"));
        using var forbidden = await client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token(role));
        using var allowed = await client.PostAsJsonAsync(path, body);
        allowed.EnsureSuccessStatusCode();
        var echo = await allowed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(fixture.Ports[service], echo.GetProperty("port").GetInt32());
        Assert.Equal(path, echo.GetProperty("path").GetString());
        Assert.Equal("POST", echo.GetProperty("method").GetString());
    }

    [Theory]
    [InlineData("/compliance-cases")]
    [InlineData("/customers/" + Id + "/compliance-cases")]
    public async Task ComplianceDirectoriesRequireTheComplianceOfficerRole(string path)
    {
        using var client = fixture.Client();
        using var anonymous = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-reader"));
        using var forbidden = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task ForwardingPreservesPutBodyAndTraceAndSanitizesHeaders()
    {
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/customers/{Id}/contact")
        {
            Content = new StringContent("sample")
        };
        const string traceId = "0123456789abcdef0123456789abcdef";
        request.Headers.Add("traceparent", $"00-{traceId}-0123456789abcdef-01");
        request.Headers.Add("X-Correlation-ID", Id);
        request.Headers.Add("X-Forwarded-For", "203.0.113.1");
        request.Headers.Add("Forwarded", "for=203.0.113.1");
        request.Headers.Add("X-User-Id", "spoofed");
        request.Headers.Add("X-Banking-Delegation", "spoofed");
        request.Headers.Authorization = new("Bearer", fixture.Token("banking-operator"));
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var echo = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PUT", echo.GetProperty("method").GetString());
        Assert.Equal("sample", echo.GetProperty("body").GetString());
        Assert.Equal(Id, echo.GetProperty("correlation").GetString());
        Assert.Equal(Id, Assert.Single(response.Headers.GetValues("X-Correlation-ID")));
        Assert.Contains(traceId, echo.GetProperty("traceparent").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain("203.0.113.1", echo.GetProperty("forwarded").GetString(), StringComparison.Ordinal);
        Assert.False(echo.GetProperty("spoofed").GetBoolean());
    }

    [Fact]
    public async Task AuthenticationAndAuthorizationDistinguishChallengesAndDenials()
    {
        using var client = fixture.Client();
        using var forgedKey = RSA.Create(2048);
        var path = $"/accounts/{Id}";
        foreach (var token in new[] { null, "invalid", fixture.Token("banking-reader", expired: true),
            fixture.Token("banking-reader", issuer: "https://other.test/"), fixture.Token("banking-reader", audience: "other"),
            fixture.Token("banking-reader", key: forgedKey) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (token is not null)
                request.Headers.Authorization = new("Bearer", token);
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", Assert.Single(response.Headers.WwwAuthenticate).Scheme);
        }

        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-operator"));
        using var forbidden = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-reader"));
        using var missingRole = await client.GetAsync($"/api/fraud-cases/{Id}/analysis");
        Assert.Equal(HttpStatusCode.Forbidden, missingRole.StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-reader", additionalRole: "fraud-reviewer"));
        using var allowed = await client.GetAsync($"/api/fraud-cases/{Id}/analysis");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Theory]
    [InlineData("/mcp")]
    [InlineData("/a2a")]
    [InlineData("/transactions/" + Id + "/fraud-history")]
    [InlineData("/credit-applications/" + Id + "/mcp-summary")]
    [InlineData("/investigations/" + Id + "/mcp-evidence")]
    [InlineData("/swagger/v1/swagger.json")]
    public async Task PrivatePathsAreUnavailable(string path)
    {
        using var client = fixture.Client();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AuthenticationLimitAndDownstreamErrorsRemainDistinct()
    {
        using var client = fixture.Client();
        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.GetAsync("/identity/antiforgery");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
        using var rejected = await client.GetAsync("/identity/antiforgery");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);

        client.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Token("banking-operator"));
        using var duplicate = await client.PostAsJsonAsync("/customers", new { });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var body = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("customer.duplicate", body.GetProperty("title").GetString());

        using var empty = await client.GetAsync("/identity/me");
        Assert.Equal(HttpStatusCode.NotFound, empty.StatusCode);
        Assert.Empty(await empty.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UnavailableDestinationReturnsGatewayProblemDetails()
    {
        await using var gateway = fixture.UnavailableGateway();
        using var client = gateway.CreateClient(new() { BaseAddress = new("https://gateway.test") });
        using var response = await client.GetAsync("/api/ai");
        Assert.True(response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task LimitsBodiesAndRequiresHttps()
    {
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/chat")
        {
            Content = new ByteArrayContent(new byte[65537])
        };
        request.Headers.Authorization = new("Bearer", fixture.Token("banking-reader"));
        using var oversized = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);

        using var insecure = new HttpRequestMessage(HttpMethod.Get, "http://gateway.test/api/ai");
        insecure.Headers.Add("X-Forwarded-Proto", "https");
        using var rejected = await client.SendAsync(insecure);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Theory]
    [InlineData("https://frontend.test", true)]
    [InlineData("https://other.test", false)]
    public async Task CorsAllowsOnlyConfiguredOrigins(string origin, bool allowed)
    {
        using var client = fixture.Client();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/ai/chat");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization, content-type");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(allowed, response.Headers.TryGetValues("Access-Control-Allow-Origin", out var values));
        if (allowed)
            Assert.Equal(origin, Assert.Single(values!));
    }

    [Fact]
    public async Task SseFlushesBeforeCompletionAndDisconnectCancelsDownstream()
    {
        using var client = fixture.Client();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/chat/stream")
        {
            Content = JsonContent.Create(new { message = "hello" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token("banking-reader"));
        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
            Assert.Equal("event: delta", await reader.ReadLineAsync(timeout.Token));
            Assert.Equal("data: first", await reader.ReadLineAsync(timeout.Token));
            Assert.False(fixture.StreamCancelled.IsCompleted);
        }
        await fixture.StreamCancelled.WaitAsync(timeout.Token);
    }
    [Fact]
    public async Task GatewayFlushesCopilotBeforeCompletionAndPropagatesDisconnect()
    {
        using var client = fixture.Client();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/copilot/stream")
        {
            Content = JsonContent.Create(new { entityType = "Transaction", entityId = Guid.NewGuid(), question = "What evidence is required?" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token("banking-reader"));
        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
            Assert.Equal("event: status", await reader.ReadLineAsync(timeout.Token));
            Assert.False(fixture.CopilotStreamCancelled.IsCompleted);
        }
        await fixture.CopilotStreamCancelled.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task GatewayForwardsWorkflowEventCursorAndFlushesBeforeDisconnect()
    {
        using var client = fixture.Client();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var path = $"/api/investigations/{Guid.NewGuid():D}/executions/{Guid.NewGuid():D}/events";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fixture.Token("banking-reader", additionalRole: "fraud-reviewer"));
        request.Headers.Add("Last-Event-ID", "11");
        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(timeout.Token));
            Assert.Equal("id: 21", await reader.ReadLineAsync(timeout.Token));
            Assert.Equal("event: stage.started", await reader.ReadLineAsync(timeout.Token));
            Assert.Equal("data: 11", await reader.ReadLineAsync(timeout.Token));
            Assert.False(fixture.WorkflowStreamCancelled.IsCompleted);
        }
        await fixture.WorkflowStreamCancelled.WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task WorkspaceServesTheShellAndAssetsWithoutOpeningApiRoutes()
    {
        var root = Directory.CreateTempSubdirectory("banksphere-workspace-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "index.html"), "<title>BankSphere</title>");
            var assets = root.CreateSubdirectory("assets");
            await File.WriteAllTextAsync(Path.Combine(assets.FullName, "index-abc123.js"), "export {};");
            await using var gateway = fixture.WorkspaceGateway(root.FullName);
            using var client = gateway.CreateClient(new() { BaseAddress = new("https://gateway.test"), AllowAutoRedirect = false });
            foreach (var route in new[] { "/app", "/app/auth/callback" })
            {
                using var shell = await client.GetAsync(route);
                Assert.Equal(HttpStatusCode.OK, shell.StatusCode);
                Assert.True(shell.Headers.CacheControl!.NoStore);
                Assert.Contains("connect-src 'self'", Assert.Single(shell.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
            }
            using var asset = await client.GetAsync("/app/assets/index-abc123.js");
            Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
            Assert.Equal("text/javascript", asset.Content.Headers.ContentType?.MediaType);
            using var unknown = await client.GetAsync("/app/assets/index.html");
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            using var api = await client.GetAsync("/api/ai/sessions");
            Assert.Equal(HttpStatusCode.Unauthorized, api.StatusCode);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
