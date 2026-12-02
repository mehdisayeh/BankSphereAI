using BankSphere.AI.Agents;
using BankSphere.AI.Api;
using BankSphere.AI.Application;
using BankSphere.AI.Infrastructure;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingApi();
builder.Services.AddScoped<IManagedApprovalGrants, ManagedApprovalGrants>();
builder.AddBankingAi();
if (builder.Services.Any(descriptor => descriptor.ServiceType == typeof(IAppendOnlySecurityAudit)))
    builder.Services.AddScoped<IInvestigationStageAudit, InvestigationStageAudit>();
builder.AddPolicyKnowledge();
if (!string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("policy-vectors")))
    builder.AddQdrantClient("policy-vectors");
builder.AddFraudEvidenceClients();
builder.Services.AddScoped<CopilotEvidenceReader>();
InvestigationMcp.Register(builder);
ComplianceA2AClient.Register(builder);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65536);
builder.Services.AddOpenTelemetry()
    .WithTracing(tracing => tracing.AddSource(BankingAiTelemetry.Name))
    .WithMetrics(metrics => metrics.AddMeter(BankingAiTelemetry.Name));

builder.AddBankSphereSwagger();
var app = builder.Build();
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapGet("/", () => TypedResults.Ok(new { service = "BankSphere AI", status = "ready" }));
app.MapBankingChat();
app.MapCopilot();
app.MapFraudAnalysis();
app.MapInvestigationWorkflow();
app.MapPersistentState();
app.MapPolicyKnowledge();
app.Run();

public partial class Program;
