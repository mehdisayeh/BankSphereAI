using System.Net.Http.Headers;
using System.Security.Claims;
using System.Threading.RateLimiting;
using BankSphere.McpServer;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;
using ModelContextProtocol.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingApi();
builder.Services.AddOptions<McpAccessOptions>().BindConfiguration("BankingMcp").Validate(options =>
    options.Timeout > TimeSpan.Zero && options.Timeout <= TimeSpan.FromSeconds(30)
    && options.RequestsPerMinute is >= 1 and <= 600, "Invalid MCP limits.").ValidateOnStart();

builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 32 * 1024);
builder.Services.AddSingleton<McpProofGate>();
builder.Services.AddScoped<BankingToolAccess>();
builder.Services.AddMcpServer().WithHttpTransport(options =>
    options.SessionMode = HttpServerSessionMode.Stateless).WithTools<BankingTools>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.OnRejected = async (context, _) =>
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            http.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds)
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
        await Results.Problem(statusCode: 429, title: "mcp.rate_limited",
            extensions: new Dictionary<string, object?> { ["correlationId"] = http.TraceIdentifier }).ExecuteAsync(http);
    };
    options.AddPolicy("banking-mcp", context =>
    {
        var subject = context.User.FindFirstValue("sub") ?? "anonymous";
        var limits = context.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<McpAccessOptions>>().Value;
        return RateLimitPartition.GetFixedWindowLimiter(subject, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limits.RequestsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});
BankingToolAccess.AddClients(builder);

var app = builder.Build();
app.Use(async (http, next) =>
{
    if (http.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
    {
        var proof = http.Request.Headers.Authorization;
        var delegation = http.Request.Headers[BankingMcpProof.DelegationHeader];
        http.Request.Headers.Remove(BankingMcpProof.DelegationHeader);
        var gate = http.RequestServices.GetRequiredService<McpProofGate>();
        if (proof.Count != 1 || delegation.Count != 1
            || !AuthenticationHeaderValue.TryParse(proof[0], out var authorization)
            || !authorization.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
            || !gate.TryAccept(delegation.ToString(), authorization.Parameter)
            || !app.Environment.IsDevelopment() && !http.Request.IsHttps)
        {
            await SecurityAuditScope.RecordProofDenialAsync(http, "mcp");
            http.Response.Headers.WWWAuthenticate = "Bearer";
            await Results.Problem(statusCode: 401, title: "mcp.authentication_required").ExecuteAsync(http);
            return;
        }

        // The banking credential is an independent delegation, validated by BankingApi before tool dispatch.
        http.Request.Headers.Authorization = $"Bearer {delegation}";
    }
    await next(http);
});
app.UseBankingApi();
app.UseRateLimiter();
app.MapMcp("/mcp").RequireAuthorization("banking-reader").RequireRateLimiting("banking-mcp");
app.MapBankSphereHealthChecks();
app.Run();

public partial class Program;
