using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using BankSphere.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;

namespace BankSphere.AI.Api;

internal static class WorkflowExecutionEndpoints
{
    internal static void MapWorkflowExecutionHistory(this WebApplication app, RouteGroupBuilder investigations)
    {
        app.MapGroup("/api/ai/workflow-executions").RequireAuthorization("banking-reader", "fraud-reviewer")
            .RequireBankingResources().MapGet("", (Guid? caseId, WorkflowState? state, DateTimeOffset? fromUtc,
                DateTimeOffset? toUtc, int? offset, int? limit, HttpContext http) =>
                ListAsync(http, caseId, new(state, fromUtc, toUtc, offset ?? 0, limit ?? 25),
                    http.BankingCollectionReadIds(BankingResource.FraudCases)))
            .RequiresScopedBankingCollection(BankingResource.FraudCases).Produces<WorkflowExecutionPage>();

        investigations.MapGet("/executions", (Guid id, WorkflowState? state, DateTimeOffset? fromUtc,
            DateTimeOffset? toUtc, int? offset, int? limit, HttpContext http) =>
            ListAsync(http, id, new(state, fromUtc, toUtc, offset ?? 0, limit ?? 25), [id]))
            .RequireBankingResource(BankingResource.FraudCases).Produces<WorkflowExecutionPage>();

        investigations.MapGet("/executions/{executionId:guid}", (Guid id, Guid executionId, HttpContext http) =>
            PersistentStateEndpoints.ExecuteAsync(http, async () =>
            {
                var evidence = await ReadCaseAsync(http, id);
                var result = await FindAsync(http, id, executionId, await ComplianceAsync(http));
                var report = result.Report;
                var assessment = report?.PolicyAssessment;
                var cited = result.Stages.Concat(report?.Stages ?? []).SelectMany(item => item.EvidenceIds)
                    .Concat(assessment?.EvidenceIds ?? []).ToHashSet();
                var allowed = ProjectEvidence(http, evidence, result.Evidence, cited);
                var allowedIds = allowed.Select(item => item.Id).ToHashSet();

                InvestigationStageResult Project(InvestigationStageResult stage) =>
                    stage with { EvidenceIds = stage.EvidenceIds.Where(allowedIds.Contains).ToArray(), RemoteCompliance = null };

                var approvals = http.RequestServices.GetRequiredService<HumanApprovalGrants>();
                var subject = http.User.FindFirstValue("sub") ?? "";
                var managed = http.RequestServices.GetService<IManagedApprovalGrants>();
                return Results.Ok(result with
                {
                    Stages = result.Stages.Select(Project).ToArray(),
                    Evidence = allowed,
                    Approvals = EnterpriseAccess.IsHuman(http.User) && (approvals.Cases(subject).Contains(id) || managed?.Cases(subject, write: false).Contains(id) == true) ? result.Approvals : [],
                    Report = report is null ? null : report with
                    {
                        Stages = report.Stages.Select(Project).ToArray(),
                        PolicyAssessment = assessment is null ? null : assessment with
                        {
                            EvidenceIds = assessment.EvidenceIds.Where(allowedIds.Contains).ToArray()
                        }
                    }
                });
            })).RequireBankingResource(BankingResource.FraudCases).Produces<WorkflowExecutionDetails>();

        investigations.MapGet("/executions/{executionId:guid}/events", (Guid id, Guid executionId, HttpContext http) =>
            PersistentStateEndpoints.ExecuteAsync(http, async () =>
            {
                var lastId = http.Request.Headers["Last-Event-ID"].ToString();
                long after = 0;
                if (lastId.Length > 0 && !long.TryParse(lastId, NumberStyles.None, CultureInfo.InvariantCulture, out after))
                    throw new InvestigationWorkflowException(400, "workflow.invalid_event_cursor");

                await ReadCaseAsync(http, id);
                var compliance = await ComplianceAsync(http);
                var execution = await FindAsync(http, id, executionId, compliance);
                if (after > execution.Execution.Status.Revision * 10 + 9)
                    throw new InvestigationWorkflowException(400, "workflow.invalid_event_cursor");
                return new ProgressStream(id, executionId, compliance, after);
            })).RequireBankingResource(BankingResource.FraudCases).Produces(200, contentType: "text/event-stream");
    }

    private static Task<IResult> ListAsync(HttpContext http, Guid? caseId, WorkflowExecutionQuery query,
        IReadOnlyCollection<Guid> candidates) => PersistentStateEndpoints.ExecuteAsync(http, async () =>
    {
        if (query.Offset < 0 || query.Offset > int.MaxValue - 101 || query.Limit is < 1 or > 100
            || query.State is { } state && !Enum.IsDefined(state)
            || query.FromUtc >= query.ToUtc)
            throw new InvestigationWorkflowException(400, "workflow.invalid_history_query");

        var authorized = new List<Guid>();
        foreach (var id in candidates)
        {
            if (caseId.HasValue && caseId != id)
                continue;
            try
            {
                await ReadCaseAsync(http, id);
                authorized.Add(id);
            }
            catch (InvestigationWorkflowException error) when (!caseId.HasValue && error.Status is 403 or 404) { }
        }
        if (caseId.HasValue && authorized.Count == 0)
            throw new InvestigationWorkflowException(404, "workflow.case_not_found");
        return Results.Ok(await History(http).ListAsync(authorized.ToArray(), await ComplianceAsync(http), query, http.RequestAborted));
    });

    private static FraudEvidenceReference[] ProjectEvidence(HttpContext http, FraudCaseEvidence current,
        IReadOnlyList<FraudEvidenceReference> recorded, HashSet<Guid> cited)
    {
        var currentAttachments = current.AttachedEvidenceIds.ToHashSet();
        var currentIndicators = current.Indicators.Select(item => item.Id).ToHashSet();
        var readableTransactions = http.BankingReadGrantIds(BankingResource.Transactions).ToHashSet();
        var canReadCustomer = http.HasBankingReadGrant(BankingResource.Customers, current.CustomerId);
        var customer = new FraudEvidenceReference(current.CustomerId, FraudEvidenceKind.Customer);
        var candidates = recorded.Count > 0 ? recorded :
            [
                new(current.TransactionId, FraudEvidenceKind.Transaction), customer,
                .. currentAttachments.Select(id => new FraudEvidenceReference(id, FraudEvidenceKind.CaseAttachment)),
                .. currentIndicators.Select(id => new FraudEvidenceReference(id, FraudEvidenceKind.CaseIndicator))
            ];

        return candidates.Where(item => cited.Contains(item.Id) && (item.Kind switch
        {
            FraudEvidenceKind.Transaction or FraudEvidenceKind.HistoricalTransaction => readableTransactions.Contains(item.Id),
            FraudEvidenceKind.Customer => canReadCustomer && item == customer,
            FraudEvidenceKind.CustomerRiskProfile => canReadCustomer && recorded.Contains(customer),
            FraudEvidenceKind.CaseAttachment => currentAttachments.Contains(item.Id),
            FraudEvidenceKind.CaseIndicator => currentIndicators.Contains(item.Id),
            _ => false
        })).OrderBy(item => item.Kind).ThenBy(item => item.Id).ToArray();
    }

    private static async Task<FraudCaseEvidence> ReadCaseAsync(HttpContext http, Guid caseId)
    {
        try
        {
            var evidence = await http.RequestServices.GetRequiredService<IFraudReadGateway>()
                .GetFraudCaseEvidenceAsync(caseId, http.RequestAborted);
            return evidence.CaseId == caseId ? evidence : throw new InvestigationWorkflowException(404, "workflow.case_not_found");
        }
        catch (FraudAnalysisException error)
        {
            throw error.Failure switch
            {
                FraudAnalysisFailure.Forbidden or FraudAnalysisFailure.Missing => new InvestigationWorkflowException(404, "workflow.case_not_found"),
                _ => new InvestigationWorkflowException(503, "workflow.case_unavailable")
            };
        }
    }

    private static async Task<bool> ComplianceAsync(HttpContext http) =>
        (await http.RequestServices.GetRequiredService<IAuthorizationService>()
            .AuthorizeAsync(http.User, null, "compliance-officer")).Succeeded;

    private static IWorkflowExecutionHistory History(HttpContext http) =>
        http.RequestServices.GetService<IWorkflowExecutionHistory>()
        ?? throw new InvestigationWorkflowException(503, "workflow.history_unavailable");

    private static async Task<WorkflowExecutionDetails> FindAsync(HttpContext http, Guid id, Guid executionId, bool compliance) =>
        await History(http).FindAsync(id, executionId, compliance, http.RequestAborted)
        ?? throw new InvestigationWorkflowException(404, "workflow.execution_not_found");

    private sealed class ProgressStream(Guid caseId, Guid executionId, bool compliance, long after) : IResult
    {
        public async Task ExecuteAsync(HttpContext http)
        {
            var token = http.RequestAborted;
            var history = History(http);
            http.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            http.Response.ContentType = "text/event-stream";
            http.Response.Headers["X-Accel-Buffering"] = "no";
            var cursor = after;
            try
            {
                await SendAsync(": connected\n\n");
                var started = TimeProvider.System.GetTimestamp();
                var heartbeat = started;
                while (TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(55))
                {
                    var batch = await history.ReadEventsAsync(caseId, executionId, compliance, cursor, token);
                    if (batch is null)
                        return;
                    foreach (var item in batch.Events)
                    {
                        var json = JsonSerializer.Serialize(item, JsonSerializerOptions.Web);
                        await SendAsync($"id: {item.Sequence.ToString(CultureInfo.InvariantCulture)}\nevent: {item.Type}\ndata: {json}\n\n");
                        cursor = item.Sequence;
                        if (item.Terminal)
                            return;
                    }
                    if (batch.Events.Count == 0 && batch.State is (WorkflowState.Completed or WorkflowState.Rejected
                        or WorkflowState.NeedsMoreEvidence or WorkflowState.Failed or WorkflowState.Cancelled))
                        return;
                    if (TimeProvider.System.GetElapsedTime(heartbeat) >= TimeSpan.FromSeconds(10))
                    {
                        await SendAsync(": keep-alive\n\n");
                        heartbeat = TimeProvider.System.GetTimestamp();
                    }
                    if (batch.Events.Count < 64)
                        await Task.Delay(TimeSpan.FromMilliseconds(250), token);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (System.Data.Common.DbException) when (http.Response.HasStarted)
            {
                // A reconnect resumes from the last flushed event.
                http.Abort();
            }

            async Task SendAsync(string frame)
            {
                await http.Response.WriteAsync(frame, token);
                await http.Response.Body.FlushAsync(token);
            }
        }
    }
}
