namespace BankSphere.AI.Contracts;

public sealed record WorkflowExecutionSummary(WorkflowStatus Status, long CaseVersion, DateTimeOffset? StartedAtUtc,
    string? CorrelationId);

public sealed record WorkflowExecutionPage(IReadOnlyList<WorkflowExecutionSummary> Items, int? NextOffset);

public sealed record WorkflowExecutionDetails(WorkflowExecutionSummary Execution,
    IReadOnlyList<InvestigationStageResult> Stages, IReadOnlyList<ApprovalRequestView> Approvals,
    WorkflowResult? Report)
{
    public IReadOnlyList<FraudEvidenceReference> Evidence { get; init; } = [];
}

public sealed record WorkflowProgressEvent(long Sequence, Guid ExecutionId, Guid CaseId, string? CorrelationId,
    DateTimeOffset OccurredAtUtc, string Type, WorkflowState State, string? Stage, string? Tool, bool Terminal);
