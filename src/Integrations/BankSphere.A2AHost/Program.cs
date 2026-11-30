using System.Net.Http.Headers;
using A2A;
using A2A.AspNetCore;
using BankSphere.A2AHost;
using BankSphere.AI.Contracts;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

Program.Build(WebApplication.CreateBuilder(args)).Run();

public partial class Program
{
    internal static WebApplication Build(WebApplicationBuilder builder, Action<IServiceCollection>? configureServices = null)
    {
        builder.AddBankingApi();
        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 16 * 1024);
        var settings = builder.Configuration.GetSection("BankingA2A").Get<CompliancePeerOptions>() ?? new();
        settings.Validate(builder.Environment.IsDevelopment());
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<PeerAuthentication>();
        builder.Services.AddSingleton<ComplianceTasks>();
        builder.Services.AddHttpClient("policy-knowledge", client =>
        {
            client.BaseAddress = new Uri(settings.KnowledgeOrigin);
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.MaxResponseContentBufferSize = 128 * 1024;
        }).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();

        configureServices?.Invoke(builder.Services);
        var app = builder.Build();
        var peer = app.Services.GetRequiredService<PeerAuthentication>();
        app.Use(async (http, next) =>
        {
            if (http.Request.Path.StartsWithSegments("/a2a", StringComparison.OrdinalIgnoreCase))
            {
                var proof = http.Request.Headers.Authorization;
                var delegation = http.Request.Headers[BankingMcpProof.DelegationHeader];
                http.Request.Headers.Remove(BankingMcpProof.DelegationHeader);
                if ((!app.Environment.IsDevelopment() && !http.Request.IsHttps) || proof.Count != 1 || delegation.Count != 1 ||
                    !AuthenticationHeaderValue.TryParse(proof[0], out var authorization)
                    || !authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
                    || !peer.TryAccept(delegation.ToString(), authorization.Parameter))
                {
                    await SecurityAuditScope.RecordProofDenialAsync(http, "a2a");
                    http.Response.Headers.WWWAuthenticate = "Bearer";
                    await Results.Problem(statusCode: 401, title: "a2a.authentication_required").ExecuteAsync(http);
                    return;
                }
                http.Request.Headers.Authorization = $"Bearer {delegation}";
            }
            await next(http);
        });
        app.UseBankingApi();
        app.MapA2A(app.Services.GetRequiredService<ComplianceTasks>(), "/a2a")
            .RequireAuthorization("banking-reader", "fraud-reviewer");
        app.MapWellKnownAgentCard(new AgentCard
        {
            Name = "BankSphere Compliance Agent",
            Description = "Returns a versioned, evidence-backed compliance policy assessment for an authorized investigation.",
            Version = "1.0.0",
            SupportedInterfaces = [new AgentInterface { Url = settings.PublicEndpoint, ProtocolBinding = "JSONRPC", ProtocolVersion = "1.0" }],
            Capabilities = new AgentCapabilities { Streaming = false, PushNotifications = false },
            DefaultInputModes = ["application/json"],
            DefaultOutputModes = ["application/json"],
            Skills = [new AgentSkill { Id = ComplianceAssessmentRequest.Skill, Name = "Compliance policy assessment",
                Description = "Assess approved customer due diligence policy evidence.", Tags = ["compliance", "policy"] }]
        });
        app.MapBankSphereHealthChecks();
        return app;
    }
}
