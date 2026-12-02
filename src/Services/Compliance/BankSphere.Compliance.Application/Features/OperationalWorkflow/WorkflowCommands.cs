using System.Text.Json.Serialization;
using BankSphere.Compliance.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.Compliance.Application;

public abstract record WorkflowCommand(long ExpectedVersion)
{
    internal abstract string Policy { get; }
    internal abstract void Apply(ComplianceCase item, string actor, DateTimeOffset now);
}

public sealed record BeginComplianceReview(long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.BeginReview(actor, now);
}

public sealed record RequestComplianceEvidence(string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.RequestEvidence(actor, Reason, now);
}

public sealed record RecordComplianceScreening(string Type, string Source, string ProtectedReference, [property: JsonRequired] bool Match, string Disposition, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.RecordScreening(Type, Source, ProtectedReference, Match, Disposition, actor, now);
}

public sealed record RecordKycReview(string Findings, string EvidenceReference, DateTimeOffset NextReviewAtUtc, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.RecordKycReview(actor, Findings, EvidenceReference, NextReviewAtUtc, now);
}

public sealed record RecordComplianceDueDiligence([property: JsonRequired] bool Enhanced, string Reason, string SourceOfFunds, string EvidenceReference, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.RecordDueDiligence(Enhanced, Reason, SourceOfFunds, actor, EvidenceReference, now);
}

public sealed record AttachComplianceDocument(string Type, string ProtectedReference, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.AttachDocument(Type, ProtectedReference, now, actor);
}

public sealed record AssessComplianceRisk([property: JsonRequired] RiskClassification Risk, string Code, string Rationale, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.AssessRisk(Risk, Code, Rationale, actor, now);
}

public sealed record RecordComplianceDecision([property: JsonRequired] bool Approved, string Rationale, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.RecordDecision(Approved, actor, Rationale, now);
}

public sealed record CloseComplianceReview(long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "compliance-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(ComplianceCase item, string actor, DateTimeOffset now) =>
        item.Close(actor, now);
}

public sealed record WorkflowUpdated(Guid Id, long Version);

public sealed class WorkflowCommandHandler(IComplianceRepository repository, TimeProvider clock)
{
    public async Task<WorkflowUpdated> Handle(Guid id, WorkflowCommand command, RequestActor actor, CancellationToken ct)
    {
        actor.Require(command.Policy);
        Guard.Against(command.ExpectedVersion < 1, "compliance.expected_version", "Expected version must be positive.");
        var item = await repository.FindAsync(Guard.Id(id, "Resource"), ct)
            ?? throw new BusinessException("compliance.not_found", "Resource does not exist.", FailureKind.NotFound);
        Guard.Against(item.Version != command.ExpectedVersion, "compliance.version",
            "The resource changed; reload and retry.", FailureKind.Conflict);
        command.Apply(item, actor.Subject, clock.GetUtcNow());
        await repository.SaveAsync(ct);
        return new(item.Id, item.Version);
    }
}
