extern alias ai;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using A2A;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Rag.Evaluation;
using BankSphere.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BankSphere.A2A.IntegrationTests;

public sealed class ComplianceNetworkTests
{
    private const string Audience = "banksphere-compliance-a2a:v1";
    private static readonly Guid CaseId = Guid.NewGuid();
    private static readonly KnowledgeSearchHit Approved = new(Guid.NewGuid(),
        new KnowledgeMetadata(Guid.NewGuid(), "Approved due diligence", "1", new DateOnly(2025, 1, 1),
            KnowledgeClassification.Restricted, ["fraud-reviewer"]), "paragraph 1",
        "An investigator must verify the stated purpose of a transaction during enhanced customer due diligence.");

    [Fact]
    public async Task DiscoversPeerAndGetsVerifiedStructuredAssessmentOverTcp()
    {
        using var bank = new PolicyFixture();
        using var host = new PeerHost(bank);
        using var discovery = new HttpClient();
        var card = await new A2ACardResolver(host.Origin, discovery).GetAgentCardAsync();
        Assert.Equal(ComplianceAssessmentRequest.Skill, Assert.Single(card.Skills).Id);
        Assert.Equal(new Uri(host.Origin, "/a2a").AbsoluteUri, Assert.Single(card.SupportedInterfaces).Url);
        using var fraud = new FraudClient(host);
        var result = await fraud.Peer.AssessAsync(Input(), default);
        Assert.Equal(ComplianceDisposition.ApprovedPolicyEvidenceAvailable, result.Disposition);
        Assert.True(ComplianceEvidenceValidator.Matches(result, [Approved]));
        Assert.False(ComplianceEvidenceValidator.Matches(result, [Approved with { Text = "Changed policy text." }]));
        Assert.Equal(1, bank.Calls);
    }

    [Fact]
    public async Task RejectsUnreachableAgentAndUntrustedArtifacts()
    {
        using var bank = new PolicyFixture { ReturnInvalidCitation = true };
        using var host = new PeerHost(bank);
        using var malicious = new FraudClient(host);
        var invalid = await Assert.ThrowsAsync<InvestigationWorkflowException>(() => malicious.Peer.AssessAsync(Input(), default));
        Assert.Equal("workflow.a2a_invalid_artifact", invalid.Code);

        using var unreachable = new FraudClient(host, new Uri($"http://127.0.0.1:{FreePort()}/a2a"));
        var outage = await Assert.ThrowsAsync<InvestigationWorkflowException>(() => unreachable.Peer.AssessAsync(Input(), default));
        Assert.Equal("workflow.a2a_unavailable", outage.Code);
    }

    [Fact]
    public async Task RejectsExpiredProofAndExpiredDelegatedJwt()
    {
        using var bank = new PolicyFixture();
        using var host = new PeerHost(bank);
        foreach (var peerProofExpired in new[] { true, false })
        {
            using var client = host.CreateSignedClient("alice", expiredProof: peerProofExpired, expiredCredential: !peerProofExpired);
            var denied = await Record.ExceptionAsync(() => client.SendMessageAsync(Message(Input())));
            var transport = Assert.IsType<HttpRequestException>(denied is A2AException ? denied.InnerException : denied);
            Assert.Equal(HttpStatusCode.Unauthorized, transport.StatusCode);
        }
        Assert.Equal(0, bank.Calls);
    }

    [Fact]
    public async Task ConcurrentDuplicateAndRestartRecoverTheSameTask()
    {
        using var bank = new PolicyFixture();
        using var host = new PeerHost(bank);
        var input = Input();
        string id;
        using (var client = host.CreateSignedClient("alice"))
        {
            var duplicates = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => client.SendMessageAsync(Message(input))));
            id = Assert.Single(duplicates.Select(item => item.Task!.Id).Distinct());
            var result = await TerminalAsync(client, id);
            Assert.Equal(TaskState.Completed, result.Status.State);
            Assert.Equal(1, bank.Calls);
            using var other = host.CreateSignedClient("bob");
            var denied = await Assert.ThrowsAsync<A2AException>(() => other.GetTaskAsync(new GetTaskRequest { Id = id }));
            Assert.Equal(A2AErrorCode.TaskNotFound, denied.ErrorCode);
        }

        host.Restart();
        using var recovered = host.CreateSignedClient("alice");
        var replay = (await recovered.SendMessageAsync(Message(input))).Task!;
        Assert.Equal(id, replay.Id);
        Assert.Equal(TaskState.Completed, replay.Status.State);
        Assert.Equal(1, bank.Calls);
    }

    [Fact]
    public async Task CancellationStopsWorkAndDoesNotAllowReplayToRestartIt()
    {
        using var bank = new PolicyFixture { Block = true };
        using var host = new PeerHost(bank);
        using var fraud = new FraudClient(host);
        var input = Input();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var assessment = fraud.Peer.AssessAsync(input, stop.Token);
        await bank.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => assessment);
        using var observer = host.CreateSignedClient("alice");
        var replay = (await observer.SendMessageAsync(Message(input))).Task!;
        Assert.Equal(TaskState.Canceled, replay.Status.State);
        await bank.Canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, bank.Calls);
    }

    [Fact]
    public async Task RetryRecoversAStableTaskAfterTransientPolicyFailure()
    {
        using var bank = new PolicyFixture { FailFirst = true };
        using var host = new PeerHost(bank);
        using var fraud = new FraudClient(host);
        var input = Input();
        var result = await fraud.Peer.AssessAsync(input, default);
        Assert.True(ComplianceEvidenceValidator.Matches(result, [Approved]));
        Assert.Equal(2, bank.Calls);
        using var observer = host.CreateSignedClient("alice");
        var replay = (await observer.SendMessageAsync(Message(input))).Task!;
        Assert.Equal(TaskState.Completed, replay.Status.State);
        Assert.Equal(2, bank.Calls);
    }

    private static async Task<AgentTask> TerminalAsync(A2AClient client, string id)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        while (true)
        {
            var task = await client.GetTaskAsync(new GetTaskRequest { Id = id }, stop.Token);
            if (task.Status.State is TaskState.Completed or TaskState.Canceled or TaskState.Failed)
                return task;
            await Task.Delay(50, stop.Token);
        }
    }

    private static ComplianceAssessmentRequest Input() => new(1, Guid.NewGuid(), CaseId, ComplianceAssessmentRequest.PolicyTopic);

    private static SendMessageRequest Message(ComplianceAssessmentRequest input) => new()
    {
        Message = new Message
        {
            MessageId = input.ExecutionId.ToString("N"), Role = Role.User,
            Parts = [Part.FromData(JsonSerializer.SerializeToElement(input, JsonSerializerOptions.Web))]
        },
        Configuration = new SendMessageConfiguration { ReturnImmediately = true }
    };

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private sealed class PeerHost : IDisposable
    {
        private readonly PolicyFixture bank;
        private readonly string folder = Path.Combine(Path.GetTempPath(), $"bs-a2a-{Guid.NewGuid():N}");
        private readonly RSA rsa = RSA.Create(2048);
        private readonly List<HttpClient> httpClients = [];
        private static readonly string[] Roles = ["banking-reader", "fraud-reviewer"];
        private WebApplication app;
        public byte[] ProofKey { get; } = RandomNumberGenerator.GetBytes(32);
        public Uri Origin { get; private set; } = new("http://127.0.0.1/");
        private const string Issuer = "https://identity.test/";

        public PeerHost(PolicyFixture bank)
        {
            this.bank = bank;
            app = Start();
        }

        public void Restart()
        {
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            app = Start();
        }

        public string Token(string subject, bool expired = false) =>
            new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer, Audience = "banksphere", TokenType = "at+jwt",
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa), SecurityAlgorithms.RsaSha256),
                NotBefore = DateTime.UtcNow.AddMinutes(-10), Expires = DateTime.UtcNow.AddMinutes(expired ? -5 : 5),
                Claims = new Dictionary<string, object> { ["sub"] = subject, ["scope"] = "banking",
                    ["role"] = Roles,
                    ["permission"] = Roles }
            });

        public A2AClient CreateSignedClient(string subject, bool expiredProof = false, bool expiredCredential = false)
        {
            var http = new HttpClient(new ProofHandler(ProofKey, Token(subject, expiredCredential), expiredProof)
            {
                InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }
            });
            httpClients.Add(http);
            return new A2AClient(new Uri(Origin, "/a2a"), http);
        }

        private WebApplication Start()
        {
            var port = FreePort();
            Origin = new Uri($"http://127.0.0.1:{port}/");
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
            builder.Configuration["BankingA2A:ProofKey"] = Convert.ToBase64String(ProofKey);
            builder.Configuration["BankingA2A:PublicEndpoint"] = new Uri(Origin, "/a2a").AbsoluteUri;
            builder.Configuration["BankingA2A:StateDirectory"] = folder;
            builder.Configuration["BankingA2A:CasesBySubject:alice:0"] = CaseId.ToString("D");
            builder.Configuration["BankingA2A:CasesBySubject:bob:0"] = CaseId.ToString("D");
            var host = Program.Build(builder, services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration>(
                        new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration { Issuer = Issuer });
                    options.TokenValidationParameters.ValidIssuer = Issuer;
                    options.TokenValidationParameters.IssuerSigningKey = new RsaSecurityKey(rsa.ExportParameters(false));
                    options.Events = new JwtBearerEvents();
                });
                services.AddHttpClient("policy-knowledge").ConfigurePrimaryHttpMessageHandler(() => new PolicyHandler(bank));
            });
            host.StartAsync().GetAwaiter().GetResult();
            return host;
        }
        public void Dispose()
        {
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            rsa.Dispose();
            foreach (var client in httpClients)
                client.Dispose();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class FraudClient : IDisposable
    {
        private readonly WebApplicationFactory<ai::Program> app;
        private readonly IServiceScope scope;
        private readonly IHttpContextAccessor accessor;
        private readonly HttpContext context;
        public IComplianceAgentPeer Peer => scope.ServiceProvider.GetRequiredService<IComplianceAgentPeer>();

        public FraudClient(PeerHost host, Uri? endpoint = null)
        {
            app = new WebApplicationFactory<ai::Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.UseSetting("BankingA2A:Endpoint", (endpoint ?? new Uri(host.Origin, "/a2a")).AbsoluteUri);
                builder.UseSetting("BankingA2A:ProofKey", Convert.ToBase64String(host.ProofKey));
                builder.UseSetting("BankingA2A:Timeout", "00:00:07");
            });
            scope = app.Services.CreateScope();
            accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            context = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new("sub", "alice")], "test")) };
            context.Request.Headers.Authorization = $"Bearer {host.Token("alice")}";
            accessor.HttpContext = context;
        }

        public void Dispose()
        {
            if (accessor.HttpContext == context)
                accessor.HttpContext = null;
            scope.Dispose();
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private sealed class ProofHandler(byte[] key, string jwt, bool expired) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
                BankingMcpProof.Create(key, jwt, DateTimeOffset.UtcNow.AddMinutes(expired ? -2 : 0), Audience));
            request.Headers.Add(BankingMcpProof.DelegationHeader, jwt);
            var response = await base.SendAsync(request, token);
            if (response.IsSuccessStatusCode)
                return response;
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException("Test A2A request failed.", null, status);
        }
    }

    private sealed class PolicyFixture : IDisposable
    {
        public int Calls;
        public bool ReturnInvalidCitation { get; init; }
        public bool FailFirst { get; init; }
        public bool Block { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Canceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Dispose() { }
    }

    private sealed class PolicyHandler(PolicyFixture fixture) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("/api/knowledge/search", request.RequestUri!.AbsolutePath);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.False(request.Headers.Contains(BankingMcpProof.DelegationHeader));
            Assert.True(request.Headers.Contains("X-Correlation-ID"));
            var call = Interlocked.Increment(ref fixture.Calls);
            fixture.Entered.TrySetResult();
            if (fixture.Block)
            {
                try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
                finally { fixture.Canceled.TrySetResult(); }
            }
            if (fixture.FailFirst && call == 1)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[] { fixture.ReturnInvalidCitation ? Approved with { ChunkId = Guid.Empty } : Approved })
            };
        }
    }
}
