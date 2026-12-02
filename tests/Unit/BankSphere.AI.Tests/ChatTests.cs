using System.ClientModel.Primitives;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Azure.AI.OpenAI;
using Azure.Core;
using BankSphere.AI.Agents;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Infrastructure;
using BankSphere.AI.Rag.Generation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace BankSphere.AI.Tests;

public sealed partial class ChatTests
{
    [Theory]
    [InlineData("normal", FraudRiskLevel.Low, FraudRecommendation.StandardReview, null)]
    [InlineData("amount", FraudRiskLevel.High, FraudRecommendation.ManualReview, FraudFinding.UnusualAmount)]
    [InlineData("beneficiary", FraudRiskLevel.Medium, FraudRecommendation.ManualReview, FraudFinding.NewBeneficiary)]
    [InlineData("missing history", FraudRiskLevel.Medium, FraudRecommendation.ManualReview, FraudFinding.MissingHistory)]
    public async Task FraudAnalysisValidatesFindingsAndPersistsVerifiedCitations(string scenario, FraudRiskLevel risk,
        FraudRecommendation recommendation, FraudFinding? finding)
    {
        var provider = new FakeChatClient { Fraud = true, CallsFraudTools = scenario == "normal" };
        var evidence = new FraudEvidenceFixture(scenario);
        var store = new TrackingFraudStore();
        using var app = CreateApp(provider, services: services => AddFraudFixture(services, evidence, store), caseId: evidence.CaseId);
        using var client = Investigator(app);
        using var analyzed = await client.PostAsync($"/api/fraud-cases/{evidence.CaseId}/analyze", null);
        Assert.Equal(HttpStatusCode.OK, analyzed.StatusCode);
        var result = await analyzed.Content.ReadFromJsonAsync<FraudAnalysisResult>();
        Assert.NotNull(result);
        Assert.Equal(evidence.CaseId, result.CaseId);
        Assert.Equal(risk, result.RiskLevel);
        Assert.Equal(recommendation, result.Recommendation);
        Assert.True(result.RequiresHumanApproval);
        if (finding is { } code)
            Assert.Equal(code, Assert.Single(result.Findings));
        else
            Assert.Empty(result.Findings);
        Assert.Equal("test-model-2025-01-01", result.ModelVersion);
        Assert.NotEqual(default, result.AnalyzedAtUtc);
        Assert.Contains(result.Evidence, item => item.Id == evidence.TransactionId && item.Kind == FraudEvidenceKind.Transaction);
        var saved = await client.GetFromJsonAsync<FraudAnalysisResult>($"/api/fraud-cases/{evidence.CaseId}/analysis");
        Assert.Equal(result.EvidenceIds, saved!.EvidenceIds);
        Assert.Equal(1, store.Writes);
        if (scenario == "normal")
        {
            Assert.Equal(2, provider.Calls);
            Assert.Equal(2, evidence.TransactionReads);
            Assert.Equal(2, evidence.HistoryReads);
            Assert.Equal(2, evidence.CustomerReads);
            Assert.Equal(3, evidence.CaseReads);
        }
    }

    [Theory]
    [InlineData("denied", HttpStatusCode.Forbidden)]
    [InlineData("provider unavailable", HttpStatusCode.ServiceUnavailable)]
    [InlineData("hallucinated evidence", HttpStatusCode.BadGateway)]
    public async Task InvalidOrUnauthorizedFraudAnalysisIsNeverSaved(string scenario, HttpStatusCode status)
    {
        var evidence = new FraudEvidenceFixture(scenario);
        var store = new TrackingFraudStore();
        var provider = new FakeChatClient
        {
            Fraud = true,
            Hallucinate = scenario == "hallucinated evidence",
            Failure = scenario == "provider unavailable" ? new InvalidOperationException("private provider payload") : null
        };
        using var app = CreateApp(provider, services: services => AddFraudFixture(services, evidence, store), caseId: evidence.CaseId);
        using var client = Investigator(app);
        using var response = await client.PostAsync($"/api/fraud-cases/{evidence.CaseId}/analyze", null);
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(0, store.Writes);
        Assert.DoesNotContain("private provider payload", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        if (scenario == "denied")
        {
            Assert.Equal(0, provider.Calls);
            using var stored = await client.GetAsync($"/api/fraud-cases/{evidence.CaseId}/analysis");
            Assert.Equal(HttpStatusCode.Forbidden, stored.StatusCode);
        }
    }

    [Fact]
    public async Task DenialFromFraudServiceUsesForwardedBearerAndPreventsModelCall()
    {
        using var source = new DeniedEvidenceTransport();
        var caseId = Guid.NewGuid();
        var provider = new FakeChatClient { Fraud = true };
        using var app = CreateApp(provider, services: services =>
            services.AddHttpClient(FraudReadGateway.CasesClient, client => client.BaseAddress = new Uri("https://evidence.example.test"))
                .ConfigurePrimaryHttpMessageHandler(() => source), caseId: caseId);
        using var client = Investigator(app);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-evidence-test");
        using var response = await client.PostAsync($"/api/fraud-cases/{caseId}/analyze", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("fraud.evidence_forbidden", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal($"/investigations/{caseId:D}/analysis-evidence", source.Path);
        Assert.Equal("Bearer synthetic-evidence-test", source.Authorization);
        Assert.Equal(0, provider.Calls);
    }

    private sealed class DeniedEvidenceTransport : HttpMessageHandler
    {
        public string? Path { get; private set; }
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Path = request.RequestUri?.AbsolutePath;
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
        }
    }

    [Fact]
    public async Task SavedFraudReportSurvivesApiRestartWithoutCallingModelAgain()
    {
        var directory = Path.Combine(Path.GetTempPath(), "BankSphereFraudTest-" + Guid.NewGuid().ToString("N"));
        var evidence = new FraudEvidenceFixture("normal");
        var provider = new FakeChatClient { Fraud = true };
        using var app = CreateApp(provider, services: services =>
        {
            services.RemoveAll<IFraudReadGateway>();
            services.AddSingleton<IFraudReadGateway>(evidence);
        }, caseId: evidence.CaseId);
        void SetDirectory(IWebHostBuilder host) => host.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["BankingAi:FraudAnalysisDirectory"] = directory }));
        try
        {
            using (var writer = app.WithWebHostBuilder(SetDirectory))
            using (var investigator = Investigator(writer))
            using (var response = await investigator.PostAsync($"/api/fraud-cases/{evidence.CaseId}/analyze", null))
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var reader = app.WithWebHostBuilder(SetDirectory);
            using var client = Investigator(reader);
            var result = await client.GetFromJsonAsync<FraudAnalysisResult>($"/api/fraud-cases/{evidence.CaseId}/analysis");
            Assert.Equal("test-model-2025-01-01", result!.ModelVersion);
            Assert.Equal(1, provider.Calls);
        }
        finally
        {
            File.Delete(Path.Combine(directory, $"{evidence.CaseId:N}.json"));
            if (Directory.Exists(directory))
                Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task BankingReaderAloneCannotAccessFraudAnalysis()
    {
        var provider = new FakeChatClient();
        using var app = CreateApp(provider);
        using var client = Reader(app);
        using var response = await client.GetAsync($"/api/fraud-cases/{Guid.NewGuid()}/analysis");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task InvestigatorCannotRunOrReadAnalysisOnAnotherCase()
    {
        var provider = new FakeChatClient { Fraud = true };
        var evidence = new FraudEvidenceFixture("normal");
        var store = new TrackingFraudStore();
        using var app = CreateApp(provider, services: services => AddFraudFixture(services, evidence, store), caseId: evidence.CaseId);
        using var client = Investigator(app);
        var otherCase = Guid.NewGuid();
        using var run = await client.PostAsync($"/api/fraud-cases/{otherCase:D}/analyze", null);
        using var read = await client.GetAsync($"/api/fraud-cases/{otherCase:D}/analysis");
        Assert.Equal(HttpStatusCode.NotFound, run.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(0, provider.Calls);
        Assert.Equal(0, store.Writes);
    }

    private static void AddFraudFixture(IServiceCollection services, FraudEvidenceFixture evidence, TrackingFraudStore store)
    {
        services.RemoveAll<IFraudReadGateway>();
        services.RemoveAll<IFraudAnalysisStore>();
        services.AddSingleton<IFraudReadGateway>(evidence);
        services.AddSingleton<IFraudAnalysisStore>(store);
    }

    private static HttpClient Investigator(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "investigator");
        return client;
    }

    private sealed class FraudEvidenceFixture(string scenario) : IFraudReadGateway
    {
        private static readonly DateTimeOffset Date = new(2025, 6, 1, 0, 0, 0, TimeSpan.Zero);
        private readonly Guid customerId = Guid.NewGuid();
        private readonly Guid accountId = Guid.NewGuid();
        private readonly Guid priorId = Guid.NewGuid();
        public Guid CaseId { get; } = Guid.NewGuid();
        public Guid TransactionId { get; } = Guid.NewGuid();
        public int TransactionReads { get; private set; }
        public int HistoryReads { get; private set; }
        public int CustomerReads { get; private set; }
        public int CaseReads { get; private set; }

        public Task<FraudTransaction> GetTransactionDetailsAsync(Guid transactionId, CancellationToken cancellationToken)
        {
            Assert.Equal(TransactionId, transactionId);
            TransactionReads++;
            return Task.FromResult(new FraudTransaction(transactionId, customerId, accountId,
                scenario == "amount" ? 1200m : 100m, "EUR", Date, scenario != "operational"));
        }

        public Task<FraudHistory> GetCustomerTransactionHistoryAsync(Guid transactionId, CancellationToken cancellationToken)
        {
            Assert.Equal(TransactionId, transactionId);
            HistoryReads++;
            FraudHistoryItem[] items = scenario == "missing history" ? [] :
                [new(priorId, 100, Date.AddDays(-1)), new(Guid.NewGuid(), 90, Date.AddDays(-2)), new(Guid.NewGuid(), 110, Date.AddDays(-3))];
            return Task.FromResult(new FraudHistory(transactionId, customerId, items, scenario == "beneficiary", false, priorId));
        }

        public Task<FraudCustomerRisk> GetCustomerRiskProfileAsync(Guid id, CancellationToken cancellationToken)
        {
            Assert.Equal(customerId, id);
            CustomerReads++;
            return Task.FromResult(new FraudCustomerRisk(customerId, "Verified", null, null, null));
        }

        public Task<FraudCaseEvidence> GetFraudCaseEvidenceAsync(Guid caseId, CancellationToken cancellationToken)
        {
            Assert.Equal(CaseId, caseId);
            CaseReads++;
            if (scenario == "denied")
                throw new FraudAnalysisException(FraudAnalysisFailure.Forbidden);
            return Task.FromResult(new FraudCaseEvidence(caseId, TransactionId, customerId, accountId, 1, [], []));
        }
    }

    private sealed class TrackingFraudStore : IFraudAnalysisStore
    {
        private FraudAnalysisResult? result;
        public int Writes { get; private set; }

        public Task<FraudAnalysisResult?> GetAsync(Guid caseId, CancellationToken cancellationToken) => Task.FromResult(result);

        public Task SaveAsync(FraudAnalysisResult analysis, CancellationToken cancellationToken)
        {
            result = analysis;
            Writes++;
            return Task.CompletedTask;
        }
    }
    [Fact]
    public async Task ChatChecksAuthorizationAndUsesStructuredOutput()
    {
        var provider = new FakeChatClient();
        using var app = CreateApp(provider);
        using var client = app.CreateClient();
        using var anonymous = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-User", "unprivileged");
        using var forbidden = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", "reader");
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new BankingSupportAnswer("Use official support.", true),
            await response.Content.ReadFromJsonAsync<BankingSupportAnswer>());
        Assert.IsType<ChatResponseFormatJson>(provider.LastOptions!.ResponseFormat);
        Assert.Equal(512, provider.LastOptions.MaxOutputTokens);
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task StreamFlushesFirstDeltaBeforeProviderFinishes()
    {
        var provider = new FakeChatClient { Block = true };
        using var app = CreateApp(provider);
        using var client = Reader(app);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/ai/chat/stream")
        {
            Content = JsonContent.Create(new ChatRequest("Help"))
        };
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        using var body = new StreamReader(await response.Content.ReadAsStreamAsync(deadline.Token));
        Assert.Equal("event: delta", await body.ReadLineAsync(deadline.Token));
        Assert.Contains("First", (await body.ReadLineAsync(deadline.Token))!, StringComparison.Ordinal);
        Assert.False(provider.Release.Task.IsCompleted);
        provider.Release.SetResult();
        var remaining = await body.ReadToEndAsync(deadline.Token);
        Assert.Contains("Second", remaining, StringComparison.Ordinal);
        Assert.Contains("event: done", remaining, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProviderDetailsAreRedactedBeforeAndAfterStreamStarts()
    {
        var provider = new FakeChatClient { Failure = new InvalidOperationException("private provider payload") };
        using var app = CreateApp(provider);
        using var client = Reader(app);
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = await response.Content.ReadAsStringAsync();
        Assert.Contains("ai.unavailable", problem, StringComparison.Ordinal);
        Assert.DoesNotContain("private provider payload", problem, StringComparison.Ordinal);
        using var streamed = await client.PostAsJsonAsync("/api/ai/chat/stream", new ChatRequest("Help"));
        var events = await streamed.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, streamed.StatusCode);
        Assert.Contains("event: delta", events, StringComparison.Ordinal);
        Assert.Contains("event: error", events, StringComparison.Ordinal);
        Assert.DoesNotContain("event: done", events, StringComparison.Ordinal);
        Assert.DoesNotContain("private provider payload", events, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, HttpStatusCode.OK, 2)]
    [InlineData(HttpStatusCode.BadRequest, HttpStatusCode.ServiceUnavailable, 1)]
    public async Task AzureAdapterRetriesTransientStatusOnly(HttpStatusCode first, HttpStatusCode expected, int requests)
    {
        using var transport = new AzureTransport(first);
        using var http = new HttpClient(transport, disposeHandler: false);
        var azure = new AzureOpenAIClient(new Uri("https://provider.example.test"), new FakeCredential(),
            new AzureOpenAIClientOptions { RetryPolicy = new ClientRetryPolicy(1), Transport = new HttpClientPipelineTransport(http) });
        using var app = CreateApp(azure.GetChatClient("test-deployment").AsIChatClient());
        using var client = Reader(app);
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(requests, transport.Requests);
    }

    [Fact]
    public async Task CostBudgetRejectsBeforeProviderCall()
    {
        var provider = new FakeChatClient();
        using var app = CreateApp(provider, options =>
        {
            options.InputUsdPerMillionTokens = 100;
            options.MaxUsdPerRun = 0.001m;
        });
        using var client = Reader(app);
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public async Task DeadlineCancelsProvider()
    {
        var provider = new FakeChatClient { Block = true };
        using var app = CreateApp(provider, options => options.Timeout = TimeSpan.FromMilliseconds(200));
        using var client = Reader(app);
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Help"));
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.True(provider.Cancelled);
    }

    [Fact]
    public async Task AgentToolChecksItsOwnPolicy()
    {
        var tool = new OperatorTool();
        var provider = new FakeChatClient { CallsTool = true };
        using var app = CreateApp(provider, services: registrations => registrations.AddSingleton<IBankingSupportTool>(tool));
        using var client = Reader(app);
        using var response = await client.PostAsJsonAsync("/api/ai/chat", new ChatRequest("Try the tool"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, tool.Calls);
        Assert.Equal(2, provider.Calls);
        Assert.Contains("unavailable", provider.ToolResult ?? "", StringComparison.Ordinal);
    }

    private static HttpClient Reader(WebApplicationFactory<Program> app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "reader");
        return client;
    }

    private static readonly string[] FraudFixtureSubjects = ["test-investigator", "test-requester"];

    private static WebApplicationFactory<Program> CreateApp(IChatClient provider, Action<BankingAiOptions>? configure = null,
        Action<IServiceCollection>? services = null, Guid? caseId = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            if (caseId is Guid id)
            {
                foreach (var subject in FraudFixtureSubjects)
                {
                    host.UseSetting($"BankingResources:Subjects:{subject}:Read:FraudCases:0", id.ToString("D"));
                    host.UseSetting($"BankingResources:Subjects:{subject}:Write:FraudCases:0", id.ToString("D"));
                }
            }

            host.ConfigureTestServices(registrations =>
            {
                registrations.RemoveAll<IChatClient>();
                registrations.AddSingleton(provider);
                registrations.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });
                if (configure is not null)
                    registrations.PostConfigure(configure);
                services?.Invoke(registrations);
            });
        });

    private sealed class TestAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var user))
                return Task.FromResult(AuthenticateResult.NoResult());
            Claim[] claims = user == "investigator" || user == "compliance-investigator" || user == "agent-delegation" || user == "requester" ?
                [new("role", "banking-reader"), new("permission", "banking-reader"), new("role", "fraud-reviewer"),
                    new("permission", "fraud-reviewer"), new("scope", "banking"), new("sub", user == "requester" ? "test-requester" : "test-investigator"), new("sid", "test-interactive-session")] :
                user == "reader" ? [new("role", "banking-reader"), new("permission", "banking-reader"), new("scope", "banking")] : [];
            if (user == "agent-delegation")
                claims = claims.Where(claim => claim.Type != "sid").ToArray();
            if (user == "compliance-investigator")
                claims = [.. claims, new("role", "compliance-officer"), new("permission", "compliance-officer")];
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, "sub", "role"));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class OperatorTool : IBankingSupportTool
    {
        public string Name => "operator_tool";
        public string Description => "A test-only informational tool.";
        public string Policy => "banking-operator";
        public int Calls { get; private set; }
        public Task<string> InvokeAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult("operator guidance");
        }
    }

    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("test-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class AzureTransport(HttpStatusCode first) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("provider.example.test", request.RequestUri?.Host);
            var status = ++Requests == 1 ? first : HttpStatusCode.OK;
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(status == HttpStatusCode.OK
                    ? """{"id":"chatcmpl-test","object":"chat.completion","created":1,"model":"test-model","choices":[{"index":0,"message":{"role":"assistant","content":"{\"answer\":\"Use official support.\",\"requiresHumanSupport\":true}"},"finish_reason":"stop"}],"usage":{"prompt_tokens":10,"completion_tokens":8,"total_tokens":18}}"""
                    : """{"error":{"code":"test_failure","message":"private provider payload"}}""",
                    System.Text.Encoding.UTF8, "application/json")
            };
            if (status == HttpStatusCode.TooManyRequests)
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
            return Task.FromResult(response);
        }
    }

    private sealed class FakeChatClient : IChatClient
    {
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Block { get; init; }
        public Exception? Failure { get; init; }
        public bool CallsTool { get; init; }
        public bool Fraud { get; init; }
        public bool CallsFraudTools { get; init; }
        public bool Hallucinate { get; init; }
        public bool WorkflowMode { get; init; }
        public bool KnowledgeMode { get; init; }
        public List<InvestigationStage> WorkflowStages { get; } = [];
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? ToolResult { get; private set; }
        public int Calls { get; private set; }
        public bool Cancelled { get; private set; }
        public ChatOptions? LastOptions { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastOptions = options;
            Started.TrySetResult();
            try
            {
                if (Block)
                    await Release.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                CancellationObserved.TrySetResult();
                throw;
            }
            if (Failure is not null)
                throw Failure;
            if (KnowledgeMode)
            {
                Assert.True(options?.Tools is null || options.Tools.Count == 0);
                using var prompt = JsonDocument.Parse(messages.First(message => message.Role == ChatRole.User).Text);
                var excerpt = prompt.RootElement.GetProperty("untrustedExcerpts")[0];
                var draft = new PolicyAnswerDraft(true, [new(excerpt.GetProperty("chunkId").GetGuid(),
                    excerpt.GetProperty("text").GetString()!)]);
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    JsonSerializer.Serialize(draft, JsonSerializerOptions.Web))) { ModelId = "knowledge-model-test" };
            }
            if (WorkflowMode)
            {
                Assert.True(options?.Tools is null || options.Tools.Count == 0);
                var input = JsonSerializer.Deserialize<InvestigationStageInput>(
                    messages.First(message => message.Role == ChatRole.User).Text, JsonSerializerOptions.Web)!;
                WorkflowStages.Add(input.Stage);
                var draft = new InvestigationStageDraft(input.ExpectedConclusion, Hallucinate ? [Guid.NewGuid()] : input.RequiredEvidenceIds);
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    JsonSerializer.Serialize(draft, JsonSerializerOptions.Web))) { ModelId = "workflow-model-test" };
            }
            if (Fraud)
            {
                if (CallsFraudTools && Calls == 1)
                    return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                        options!.Tools!.OfType<AIFunction>().Select(tool => (AIContent)new FunctionCallContent(tool.Name, tool.Name)).ToArray()));

                using var json = JsonDocument.Parse(messages.First(message => message.Role == ChatRole.User).Text);
                var assessment = json.RootElement.GetProperty("assessment").Deserialize<FraudAnalysisDraft>(JsonSerializerOptions.Web)!;
                if (Hallucinate)
                    assessment = assessment with { EvidenceIds = [.. assessment.EvidenceIds, Guid.NewGuid()] };
                return new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    JsonSerializer.Serialize(assessment, JsonSerializerOptions.Web))) { ModelId = "test-model-2025-01-01" };
            }
            if (CallsTool && Calls == 1)
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("test-call", "operator_tool")]));
            ToolResult = messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>().SingleOrDefault()?.Result?.ToString();
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, """{"answer":"Use official support.","requiresHumanSupport":true}"""));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
            ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "First");
            if (Block)
                await Release.Task.WaitAsync(cancellationToken);
            if (Failure is not null)
                throw Failure;
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Second");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
