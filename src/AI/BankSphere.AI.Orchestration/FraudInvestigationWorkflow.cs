using BankSphere.AI.Application;
using BankSphere.AI.Contracts;

namespace BankSphere.AI.Orchestration;

public sealed class FraudInvestigationWorkflow(IFraudReadGateway reads, WorkflowCheckpointService checkpoints,
    ConcurrentEvidenceWorkflow concurrent, SequentialInvestigationWorkflow sequential, TimeProvider clock,
    InvestigationWorkflowLimits limits, IWorkflowExecutionHistory? history = null)
{
    public Task<WorkflowStatus> StartAsync(Guid caseId, CancellationToken token, string? actor = null) =>
        StartAsync(caseId, actor, null, token);

    public async Task<WorkflowStatus> StartAsync(Guid caseId, string? actor, string? correlationId, CancellationToken token)
    {
        var evidence = await AuthorizedCaseAsync(caseId, token);
        var current = await checkpoints.GetAsync(caseId, token);
        var now = clock.GetUtcNow();
        var sameCaseVersion = current?.CaseVersion == evidence.CaseVersion;
        if (current is not null && sameCaseVersion && (current.Status.State != WorkflowState.Running || current.LeaseUntilUtc > now))
            return current.Status;

        var revision = (current?.Status.Revision ?? 0) + 1;
        var running = new WorkflowCheckpoint(new WorkflowStatus(sameCaseVersion ? current!.Status.ExecutionId : Guid.NewGuid(), caseId,
            WorkflowState.Running, revision, null, null, now, "collect_evidence"), evidence.CaseVersion, now + limits.Timeout + TimeSpan.FromSeconds(15), null, null,
            sameCaseVersion ? current!.RequestedBy ?? actor : actor,
            sameCaseVersion ? current!.CorrelationId ?? correlationId : correlationId,
            Activities: [new(sameCaseVersion ? "workflow.resumed" : "workflow.started"), new("stage.started", "collect_evidence")]);
        if (!await checkpoints.TrySaveAsync(running, current?.Status.Revision, token))
            return (await checkpoints.GetAsync(caseId, token))!.Status;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(limits.Timeout);
        using var recording = new SemaphoreSlim(1);
        async Task RecordAsync(WorkflowActivity activity, InvestigationStageResult? stage, CancellationToken cancellation)
        {
            if (history is null)
                return;
            await recording.WaitAsync(cancellation);
            try
            {
                var updated = running with
                {
                    Status = running.Status with { Revision = running.Status.Revision + 1, UpdatedAtUtc = clock.GetUtcNow() },
                    Stages = stage is null ? running.Stages : [.. running.Stages ?? [], stage],
                    Activities = [activity]
                };
                if (!await checkpoints.TrySaveAsync(updated, running.Status.Revision, cancellation))
                    throw new InvestigationWorkflowException(409, "workflow.execution_superseded");
                running = updated;
            }
            finally
            {
                recording.Release();
            }
        }

        WorkflowCheckpoint next;
        try
        {
            await RecordAsync(new("tool.started", "collect_evidence", "read_transaction"), null, deadline.Token);
            var transaction = await reads.GetTransactionDetailsAsync(evidence.TransactionId, deadline.Token);
            if (!transaction.IsSynthetic || transaction.Id != evidence.TransactionId || transaction.CustomerId != evidence.CustomerId
                || transaction.AccountId != evidence.AccountId)
                throw new FraudAnalysisException(FraudAnalysisFailure.InvalidSource);
            await RecordAsync(new("tool.completed", "collect_evidence", "read_transaction"), null, deadline.Token);
            var context = new WorkflowExecutionContext(running.Status.ExecutionId, evidence, transaction);
            var gathered = await concurrent.RunAsync(context, (activity, cancellation) => RecordAsync(activity, null, cancellation), deadline.Token);
            var reviewing = running with { Status = running.Status with { Revision = running.Status.Revision + 1,
                CurrentStep = "agent_review", UpdatedAtUtc = clock.GetUtcNow() },
                Activities = [new("evidence.collected", "collect_evidence"), new("stage.completed", "collect_evidence")],
                Evidence = FraudAnalysisValidator.Evidence(transaction, evidence, gathered.History?.Records, gathered.Risk?.Profile)
                    .Distinct().ToArray() };
            if (!await checkpoints.TrySaveAsync(reviewing, running.Status.Revision, deadline.Token))
                return (await checkpoints.GetAsync(caseId, deadline.Token))!.Status;
            running = reviewing;
            var report = await sequential.RunAsync(context, gathered, RecordAsync, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            next = Move(running, WorkflowState.AwaitingApproval, route: report.Route) with { Report = report };
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            await StoreTerminalAsync(running, Move(running, WorkflowState.Cancelled));
            throw new OperationCanceledException(token);
        }
        catch (Exception error)
        {
            var code = deadline.IsCancellationRequested ? "workflow.timeout" : error switch
            {
                FraudAnalysisException { Failure: FraudAnalysisFailure.Forbidden } => "workflow.evidence_forbidden",
                InvestigationWorkflowException failure => failure.Code,
                _ => "workflow.analysis_unavailable"
            };
            next = Move(running, WorkflowState.Failed, failure: code);
            await StoreTerminalAsync(running, next);
            if (code == "workflow.evidence_forbidden")
                throw new InvestigationWorkflowException(403, code);
            return next.Status;
        }
        return await StoreTerminalAsync(running, next);
    }

    public async Task<WorkflowStatus> GetStatusAsync(Guid caseId, CancellationToken token) =>
        (await GetAuthorizedAsync(caseId, token)).Status;

    public async Task<WorkflowReport> GetReportAsync(Guid caseId, CancellationToken token)
    {
        var checkpoint = await GetAuthorizedAsync(caseId, token);
        return checkpoint.Report is { } report
            ? new WorkflowReport(checkpoint.Status.State, report)
            : throw new InvestigationWorkflowException(404, "workflow.report_not_found");
    }

    public async Task<WorkflowStatus> DecideAsync(Guid caseId, WorkflowApprovalRequest request, string actor,
        bool hasCompliancePermission, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(actor) || request.Approve is null || request.ExecutionId == Guid.Empty || request.Revision < 1)
            throw new InvestigationWorkflowException(400, "workflow.invalid_decision");
        var current = await GetAuthorizedAsync(caseId, token);
        if (current.Status.Route == InvestigationRoute.EnhancedCompliance && !hasCompliancePermission)
            throw new InvestigationWorkflowException(403, "workflow.compliance_approval_required");
        var desired = request.Approve.Value ? WorkflowState.Completed : WorkflowState.Rejected;
        if (current.Status.ExecutionId != request.ExecutionId)
            throw new InvestigationWorkflowException(409, "workflow.invalid_transition");
        if (ReplayedDecision(current, desired, request, actor))
            return current.Status;
        if (current.Status.State != WorkflowState.AwaitingApproval || current.Status.Revision != request.Revision || current.Report is null)
            throw new InvestigationWorkflowException(409, "workflow.invalid_transition");
        if (string.IsNullOrWhiteSpace(current.RequestedBy) || string.Equals(current.RequestedBy, actor, StringComparison.Ordinal))
            throw new InvestigationWorkflowException(403, "approval.separation_of_duties");

        // Publishing the already-reviewed report is the only consequential transition.
        var next = Move(current, desired, route: current.Status.Route) with { DecidedBy = actor };
        if (await checkpoints.TrySaveAsync(next, request.Revision, token))
            return next.Status;
        var latest = await checkpoints.GetAsync(caseId, token);
        return latest is not null && ReplayedDecision(latest, desired, request, actor) ? latest.Status
            : throw new InvestigationWorkflowException(409, "workflow.invalid_transition");
    }

    private static bool ReplayedDecision(WorkflowCheckpoint current, WorkflowState desired, WorkflowApprovalRequest request, string actor) =>
        current.Status.ExecutionId == request.ExecutionId && current.Status.State == desired
        && current.Status.Revision - 1 == request.Revision && current.DecidedBy == actor;

    private async Task<WorkflowStatus> StoreTerminalAsync(WorkflowCheckpoint running, WorkflowCheckpoint next)
    {
        using var commit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        if (await checkpoints.TrySaveAsync(next, running.Status.Revision, commit.Token))
            return next.Status;
        return (await checkpoints.GetAsync(running.Status.CaseId, commit.Token))!.Status;
    }

    private WorkflowCheckpoint Move(WorkflowCheckpoint previous, WorkflowState state, InvestigationRoute? route = null, string? failure = null) =>
        previous with
        {
            Status = previous.Status with { State = state, Route = route, Failure = failure,
                Revision = previous.Status.Revision + 1, UpdatedAtUtc = clock.GetUtcNow(),
                CurrentStep = state == WorkflowState.AwaitingApproval ? "human_approval" : "finished" },
            LeaseUntilUtc = null,
            Activities = null
        };

    private async Task<WorkflowCheckpoint> GetAuthorizedAsync(Guid caseId, CancellationToken token)
    {
        var evidence = await AuthorizedCaseAsync(caseId, token);
        var current = await checkpoints.GetAsync(caseId, token)
            ?? throw new InvestigationWorkflowException(404, "workflow.not_found");
        if (current.CaseVersion != evidence.CaseVersion)
            throw new InvestigationWorkflowException(409, "workflow.case_changed");
        return current;
    }

    private async Task<FraudCaseEvidence> AuthorizedCaseAsync(Guid caseId, CancellationToken token)
    {
        try
        {
            var evidence = await reads.GetFraudCaseEvidenceAsync(caseId, token);
            if (evidence.CaseId == caseId && caseId != Guid.Empty && evidence.CustomerId != Guid.Empty
                && evidence.TransactionId != Guid.Empty && evidence.AccountId != Guid.Empty
                && evidence.Indicators is not null && evidence.AttachedEvidenceIds is not null)
                return evidence;
            throw new InvestigationWorkflowException(502, "workflow.invalid_case");
        }
        catch (FraudAnalysisException error)
        {
            throw error.Failure switch
            {
                FraudAnalysisFailure.Missing => new InvestigationWorkflowException(404, "workflow.case_not_found"),
                FraudAnalysisFailure.Forbidden => new InvestigationWorkflowException(403, "workflow.evidence_forbidden"),
                _ => new InvestigationWorkflowException(503, "workflow.case_unavailable")
            };
        }
    }
}

public sealed record InvestigationWorkflowLimits(TimeSpan Timeout);
