using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Claims;

namespace BankSphere.ServiceDefaults;

internal static partial class SecurityAuditMiddleware
{
    internal static async Task RecordProofDenialAsync(HttpContext http, string protocol)
    {
        if (http.RequestServices.GetService<IAppendOnlySecurityAudit>() is not { } audit)
            return;
        var correlation = Guid.TryParse(http.Request.Headers["X-Correlation-ID"], out var supplied)
            ? supplied.ToString("D") : Guid.NewGuid().ToString("D");
        http.Response.Headers["X-Correlation-ID"] = correlation;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            await audit.AppendAsync(new SecurityAuditRecord(null, $"{protocol}.peer_proof", null, null,
                TimeProvider.System.GetUtcNow(), "denied", correlation), deadline.Token);
        }
        catch (Exception error) when (error is System.Data.Common.DbException or OperationCanceledException or TimeoutException)
        {
            AuditUnavailable(http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("BankSphere.Security"), correlation);
        }
    }

    public static void UseBankingAudit(this WebApplication app)
    {
        if (app.Services.GetService<IAppendOnlySecurityAudit>() is not { } audit)
            return;
        app.Use(async (http, next) =>
        {
            if (http.GetEndpoint() is not RouteEndpoint endpoint || endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Count == 0)
            {
                await next(http);
                return;
            }

            var route = endpoint.RoutePattern.RawText ?? "protected-endpoint";
            var resource = RouteId(http, "id") ?? RouteId(http, "accountId");
            var isCase = route.StartsWith("/api/fraud-cases/", StringComparison.Ordinal)
                || route.StartsWith("/api/investigations/", StringComparison.Ordinal)
                || route.StartsWith("/investigations/", StringComparison.Ordinal);
            var entry = new SecurityAuditRecord(http.User.Identity?.IsAuthenticated == true ? http.User.FindFirstValue("sub") : null,
                $"{http.Request.Method} {route}", resource, isCase ? resource : null, TimeProvider.System.GetUtcNow(),
                "received", http.TraceIdentifier, EvidenceOrApprovalId: route.StartsWith("/api/approvals/", StringComparison.Ordinal) ? resource : null);
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4)))
            {
                try { await audit.AppendAsync(entry, deadline.Token); }
                catch (Exception error) when (error is System.Data.Common.DbException or OperationCanceledException or TimeoutException)
                {
                    AuditUnavailable(app.Logger, entry.CorrelationId);
                    await Results.Problem(statusCode: 503, title: "security.audit_unavailable").ExecuteAsync(http);
                    return;
                }
            }

            var outcome = "failed";
            try
            {
                await next(http);
                outcome = http.Response.StatusCode switch { 401 or 403 => "denied", >= 400 => "failed", _ => "allowed" };
            }
            finally
            {
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                try
                {
                    if (http.Items.TryGetValue(typeof(SecurityAuditScope), out var details) && details is SecurityAuditScope scope)
                    {
                        entry = entry with { Operation = scope.Operation, CaseId = scope.CaseId ?? entry.CaseId,
                            ResourceId = scope.ResourceId ?? entry.ResourceId, AgentVersion = scope.AgentVersion,
                            EvidenceOrApprovalId = scope.ReferenceId ?? entry.EvidenceOrApprovalId };
                        outcome = scope.Outcome ?? outcome;
                    }
                    await audit.AppendAsync(entry with { Outcome = outcome, Timestamp = TimeProvider.System.GetUtcNow() }, deadline.Token);
                }
                catch (Exception error) when (error is System.Data.Common.DbException or OperationCanceledException or TimeoutException)
                {
                    AuditUnavailable(app.Logger, entry.CorrelationId);
                }
            }
        });
    }

    private static Guid? RouteId(HttpContext http, string name) =>
        Guid.TryParse(http.Request.RouteValues[name]?.ToString(), out var id) && id != Guid.Empty ? id : null;

    [LoggerMessage(EventId = 950, Level = LogLevel.Critical, Message = "Security audit unavailable for correlation {CorrelationId}")]
    private static partial void AuditUnavailable(ILogger logger, string correlationId);
}

public sealed record SecurityAuditScope(string Operation, Guid? ResourceId, Guid? CaseId, Guid? ReferenceId = null,
    string? AgentVersion = null, string? Outcome = null)
{
    public static Task RecordProofDenialAsync(HttpContext context, string protocol) =>
        SecurityAuditMiddleware.RecordProofDenialAsync(context, protocol);

    public void Apply(HttpContext? context)
    {
        if (context is not null)
            context.Items[typeof(SecurityAuditScope)] = this;
    }
}
