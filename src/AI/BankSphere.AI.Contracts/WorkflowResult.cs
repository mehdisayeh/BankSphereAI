using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<InvestigationRoute>))]
public enum InvestigationRoute { Normal, EnhancedCompliance, MissingEvidence, ManualEscalation }

[JsonConverter(typeof(JsonStringEnumConverter<InvestigationNextStep>))]
public enum InvestigationNextStep { StandardReview, ComplianceOfficerReview, ResolveEvidenceGaps, EscalateToInvestigator }

[JsonConverter(typeof(JsonStringEnumConverter<WorkflowState>))]
public enum WorkflowState { Running, AwaitingApproval, NeedsMoreEvidence, Completed, Rejected, Failed, Cancelled }

[JsonConverter(typeof(JsonStringEnumConverter<InvestigationStage>))]
public enum InvestigationStage { Transaction, Compliance, Evidence, Supervisor, Report }

[JsonConverter(typeof(JsonStringEnumConverter<InvestigationConclusion>))]
public enum InvestigationConclusion { Clear, Review, Missing, Normal, EnhancedCompliance, MissingEvidence, ManualEscalation }

[JsonConverter(typeof(JsonStringEnumConverter<EvidenceBranch>))]
public enum EvidenceBranch { TransactionHistory, CustomerRisk, Policy }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InvestigationStageDraft(
    [property: JsonRequired] InvestigationConclusion Conclusion,
    [property: JsonRequired] IReadOnlyList<Guid> EvidenceIds);

public sealed record InvestigationStageResult(InvestigationStage Stage, InvestigationConclusion Conclusion,
    IReadOnlyList<Guid> EvidenceIds, string ModelVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ComplianceAssessment? RemoteCompliance = null);

public sealed record WorkflowResult(Guid ExecutionId, Guid CaseId, long CaseVersion, InvestigationRoute Route,
    InvestigationNextStep NextStep, string PolicyVersion, FraudAnalysisDraft? PolicyAssessment, IReadOnlyList<EvidenceBranch> UnavailableSources,
    IReadOnlyList<InvestigationStageResult> Stages, DateTimeOffset DraftedAtUtc);

public sealed record WorkflowStatus(Guid ExecutionId, Guid CaseId, WorkflowState State, long Revision,
    InvestigationRoute? Route, string? Failure, DateTimeOffset UpdatedAtUtc, string? CurrentStep = null);

public sealed record WorkflowReport(WorkflowState State, WorkflowResult Report);

public sealed record WorkflowApprovalRequest(Guid ExecutionId, long Revision, bool? Approve);
