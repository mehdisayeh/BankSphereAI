using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed record WorkflowExecutionContext(Guid ExecutionId, FraudCaseEvidence Case, FraudTransaction Transaction);

public sealed record WorkflowCheckpoint(WorkflowStatus Status, long CaseVersion, DateTimeOffset? LeaseUntilUtc,
    WorkflowResult? Report, string? DecidedBy, string? RequestedBy = null,
    string? CorrelationId = null, IReadOnlyList<InvestigationStageResult>? Stages = null,
    IReadOnlyList<WorkflowActivity>? Activities = null, IReadOnlyList<FraudEvidenceReference>? Evidence = null);

public interface IWorkflowCheckpointRepository
{
    Task<WorkflowCheckpoint?> GetAsync(Guid caseId, CancellationToken cancellationToken);
    Task<bool> TrySaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken cancellationToken);
}

public sealed record InvestigationStageInput(InvestigationStage Stage, InvestigationConclusion ExpectedConclusion,
    IReadOnlyList<Guid> AllowedEvidenceIds, IReadOnlyList<Guid> RequiredEvidenceIds, object Facts, Guid? ExecutionId = null, Guid? CaseId = null);

public interface IInvestigationAgentRunner
{
    Task<InvestigationStageResult> RunAsync(InvestigationStageInput input, CancellationToken cancellationToken);
}

public sealed class InvestigationWorkflowException(int status, string code) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}
