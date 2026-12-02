using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.AI.Domain;
using BankSphere.AI.Infrastructure;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using Microsoft.AspNetCore.Authorization;

namespace BankSphere.AI.Api;

internal static class PersistentStateEndpoints
{
    public static void MapPersistentState(this WebApplication app)
    {
        app.MapGet("/operations/dashboard/ai", (DateTimeOffset? fromUtc, DateTimeOffset? toUtc, string? interval,
            HttpContext http, TimeProvider clock) => ExecuteAsync(http, async () =>
        {
            var now = clock.GetUtcNow();
            var window = DashboardWindow.Parse(fromUtc, toUtc, interval, now);
            if (window is null) return Problem(400, "dashboard.invalid_window", http);
            var (actor, compliance) = await InvestigatorAsync(http);
            var dashboard = await ApprovalService(http).DashboardAsync(actor, compliance, window.FromUtc, window.ToUtc, http.RequestAborted);
            return Results.Ok(new DashboardSection(now, window, new Dictionary<string, IReadOnlyList<DashboardValue>>
            {
                ["workflowsByState"] = dashboard.Workflows.Select(item => new DashboardValue(item.State, item.Count)).ToArray(),
                ["pendingApprovals"] = [new("pendingApprovals", dashboard.PendingApprovals)]
            }, new Dictionary<string, IReadOnlyList<DashboardValue>>
            {
                ["executionStarts"] = window.CountTrend(dashboard.DailyStarts)
            }));
        })).RequireAuthorization("banking-reader", "fraud-reviewer").Produces<DashboardSection>();

        app.MapGroup("").RequireBankingResources().MapGet("/operations/audit/ai-approvals",
            ([AsParameters] OperationalAuditEndpoints.OperationalAuditFilters filters, HttpContext http) => ExecuteAsync(http, async () =>
        {
            var offset = filters.Offset ?? 0;
            var limit = filters.Limit ?? 25;
            Guard.Against(offset is < 0 or > 1_000_000 || limit is < 1 or > 100 || filters.From > filters.To
                || filters.Actor?.Length > 256 || filters.Action?.Length > 80 || filters.Correlation?.Length > 128,
                "audit.filters", "Invalid audit filters.");
            if (filters.Domain is not (null or "ai-approvals") || filters.EntityType is not (null or "approval")
                || filters.Outcome is not (null or "succeeded"))
                return Results.Ok(new ApprovalAuditPage([], null));

            var (actor, compliance) = await InvestigatorAsync(http);
            return Results.Ok(await ApprovalService(http).AuditAsync(actor, compliance, http.BankingCollectionReadIds(BankingResource.FraudCases),
                new(filters.Actor, filters.Entity, filters.Action, filters.From, filters.To, filters.Correlation, offset, limit), http.RequestAborted));
        })).RequireAuthorization("banking-reader", "fraud-reviewer").RequiresScopedBankingCollection(BankingResource.FraudCases);

        var approvals = app.MapGroup("/api/approvals").RequireAuthorization("banking-reader", "fraud-reviewer");
        approvals.MapGet("/pending", (Guid? before, HttpContext http) => ExecuteAsync(http, async () =>
        {
            var (actor, compliance) = await InvestigatorAsync(http);
            return Results.Ok(await ApprovalService(http).PendingAsync(actor, compliance, before, http.RequestAborted));
        }));
        approvals.MapGet("/{id:guid}", (Guid id, HttpContext http) => ExecuteAsync(http, async () =>
        {
            var (actor, compliance) = await InvestigatorAsync(http);
            return Results.Ok(await ApprovalService(http).GetAsync(id, actor, compliance, http.RequestAborted));
        }));
        MapDecision("/approve", ApprovalDecision.Approve);
        MapDecision("/reject", ApprovalDecision.Reject);
        MapDecision("/request-evidence", ApprovalDecision.RequestMoreEvidence);

        void MapDecision(string route, ApprovalDecision action) =>
            approvals.MapPost("/{id:guid}" + route, (Guid id, ApprovalDecisionRequest request, HttpContext http) =>
                ExecuteAsync(http, async () => Results.Ok(await DecideAsync(http, id, request.CheckpointVersion, action))));

        var sessions = app.MapGroup("/api/ai/sessions").RequireAuthorization("banking-reader");
        sessions.MapPost("", (Delegate)((HttpContext http) => ExecuteAsync(http, async () =>
        {
            var session = await SessionService(http).CreateAsync(SessionOwner(http), http.RequestAborted);
            return Results.Created($"/api/ai/sessions/{session.Id:D}", session with { AuthorizedUserId = Subject(http) });
        })));
        sessions.MapGet("/{id:guid}", (Guid id, HttpContext http) => ExecuteAsync(http, async () =>
            Results.Ok((await SessionService(http).GetAsync(id, SessionOwner(http), http.RequestAborted))
                with { AuthorizedUserId = Subject(http) }))).Produces<AgentSession>();
        sessions.MapGet("", (string? search, int? offset, int? limit, HttpContext http) => ExecuteAsync(http, async () =>
            Results.Ok(await SessionService(http).ListAsync(SessionOwner(http), search, offset ?? 0, limit ?? 25, http.RequestAborted)))).Produces<ConversationPage>();
        sessions.MapPatch("/{id:guid}", (Guid id, RenameConversationRequest request, HttpContext http) =>
            ExecuteAsync(http, async () => Results.Ok(await SessionService(http).RenameAsync(id, SessionOwner(http), request, http.RequestAborted)))).Produces<ConversationSummary>();
        sessions.MapDelete("/{id:guid}", (Guid id, long revision, HttpContext http) => ExecuteAsync(http, async () =>
        {
            await SessionService(http).DeleteAsync(id, SessionOwner(http), revision, http.RequestAborted);
            return Results.NoContent();
        })).Produces(StatusCodes.Status204NoContent);
        sessions.MapPost("/{id:guid}/chat", (Guid id, SessionChatRequest request, HttpContext http) =>
            ExecuteAsync(http, async () => Results.Ok(await SessionService(http).ChatAsync(id, SessionOwner(http), request, http.RequestAborted))));
    }

    internal static async Task<WorkflowStatus> DecideAsync(HttpContext http, Guid id, long version,
        ApprovalDecision decision, Guid? expectedCase = null)
    {
        var (actor, compliance) = await InvestigatorAsync(http);
        var service = ApprovalService(http);
        var item = await service.GetAsync(id, actor, compliance, http.RequestAborted);
        if (expectedCase is Guid caseId && item.InvestigationId != caseId)
            throw new InvestigationWorkflowException(404, "approval.not_found");
        new SecurityAuditScope($"approval.{decision}", id, item.InvestigationId, id).Apply(http);
        return await service.DecideAsync(id, version, decision, actor, true, compliance, http.TraceIdentifier, http.RequestAborted);
    }

    private static async Task<(string Actor, bool Compliance)> InvestigatorAsync(HttpContext http)
    {
        var actor = Subject(http);
        // Interactive identity is established during token validation.
        if (string.IsNullOrWhiteSpace(actor) || !EnterpriseAccess.IsHuman(http.User))
            throw new InvestigationWorkflowException(403, "approval.human_required");
        var authorization = http.RequestServices.GetRequiredService<IAuthorizationService>();
        return (actor, (await authorization.AuthorizeAsync(http.User, null, "compliance-officer")).Succeeded);
    }

    private static string SessionOwner(HttpContext http) =>
        http.RequestServices.GetService<EnterpriseAccess>() is { } enterprise
            ? $"{enterprise.TenantId:D}:{Subject(http)}" : Subject(http);

    private static string Subject(HttpContext http) => http.User.FindFirstValue("sub") ?? "";
    private static HumanApprovalService ApprovalService(HttpContext http) =>
        http.RequestServices.GetService<HumanApprovalService>() ?? throw new InvestigationWorkflowException(503, "approval.storage_unavailable");
    private static AgentSessionService SessionService(HttpContext http) =>
        http.RequestServices.GetService<AgentSessionService>() ?? throw new InvestigationWorkflowException(503, "session.storage_unavailable");

    internal static async Task<IResult> ExecuteAsync(HttpContext http, Func<Task<IResult>> run)
    {
        http.Response.Headers.CacheControl = "no-store";
        try { return await run(); }
        catch (InvestigationWorkflowException error) { return Problem(error.Status, error.Code, http); }
        catch (ChatFailureException error) { return ChatEndpoints.Problem(error.Failure, http); }
        catch (Exception error) when (error is DbException or CryptographicException or TimeoutException)
        {
            return Problem(503, "state.storage_unavailable", http);
        }
    }

    private static IResult Problem(int status, string code, HttpContext http) =>
        Results.Problem(statusCode: status, title: code, extensions: new Dictionary<string, object?>
        {
            ["code"] = code, ["correlationId"] = http.TraceIdentifier
        });
}
