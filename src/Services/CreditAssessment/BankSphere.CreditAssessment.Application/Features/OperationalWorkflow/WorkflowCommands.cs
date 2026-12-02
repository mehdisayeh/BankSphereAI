using System.Text.Json.Serialization;
using BankSphere.CreditAssessment.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.CreditAssessment.Application;

public abstract record WorkflowCommand(long ExpectedVersion)
{
    internal abstract string Policy { get; }
    internal abstract void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy);
}

public sealed record BeginCreditAssessment(string Officer, string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        item.BeginAssessment(Officer, now, actor, Reason);
}

public sealed record RequestCreditDocuments(string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        RequestDocuments(item, actor, now);

    private void RequestDocuments(CreditApplication item, string actor, DateTimeOffset now)
    {
        if (item.Status == CreditApplicationStatus.Assessing)
            item.RequireAssignedOfficer(actor);
        item.RequestAdditionalDocuments(actor, Reason, now);
    }
}

public sealed record AttachCreditDocument(string Type, string ProtectedReference, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        item.AttachDocument(Type, ProtectedReference, now, actor);
}

public sealed record ResubmitCreditApplication(long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        Resubmit(item, actor, now);

    private static void Resubmit(CreditApplication item, string actor, DateTimeOffset now)
    {
        Guard.Against(item.Status != CreditApplicationStatus.AwaitingDocuments, "credit.transition",
            "Only applications awaiting documents may be resubmitted.", FailureKind.Conflict);
        item.SubmitApplication(now, actor);
    }
}

public sealed record RecordCreditAssessment(IReadOnlyList<CreditFactorInput> Factors, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        item.RecordAssessment(CreditAssessmentInput.Evaluate(item, policy, Factors, actor, now), now);
}

public sealed record RecordCreditRecommendation([property: JsonRequired] CreditDecisionRecommendation Recommendation, string Rationale, string EvidenceReference, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        Recommend(item, actor, now);

    private void Recommend(CreditApplication item, string actor, DateTimeOffset now)
    {
        item.RequireAssignedOfficer(actor);
        Guard.Against(!item.Documents.Any(document => document.ProtectedReference == EvidenceReference),
            "credit.evidence", "Recommendation must reference an attached document.");
        item.RecommendDecision(Recommendation, Rationale, EvidenceReference, actor, now);
    }
}

public sealed record RequestCreditReview(string Reviewer, string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        RequestReview(item, actor, now);

    private void RequestReview(CreditApplication item, string actor, DateTimeOffset now)
    {
        item.RequireAssignedOfficer(actor);
        item.RequestHumanReview(Reviewer, Reason, now, actor);
    }
}

public sealed record RecordCreditDecision([property: JsonRequired] bool Approved, string Rationale, string EvidenceReference, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "credit-officer";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(CreditApplication item, string actor, DateTimeOffset now, ICreditAssessmentPolicy? policy) =>
        item.RecordHumanDecision(Approved, Rationale, EvidenceReference, actor, now);
}

public sealed record WorkflowUpdated(Guid Id, long Version);

public sealed class WorkflowCommandHandler(ICreditApplicationRepository repository, TimeProvider clock,
    IEnumerable<ICreditAssessmentPolicy> policies)
{
    public async Task<WorkflowUpdated> Handle(Guid id, WorkflowCommand command, RequestActor actor, CancellationToken ct)
    {
        actor.Require(command.Policy);
        Guard.Against(command.ExpectedVersion < 1, "credit.expected_version", "Expected version must be positive.");
        var item = await repository.FindAsync(Guard.Id(id, "Resource"), ct)
            ?? throw new BusinessException("credit.not_found", "Resource does not exist.", FailureKind.NotFound);
        Guard.Against(item.Version != command.ExpectedVersion, "credit.version",
            "The resource changed; reload and retry.", FailureKind.Conflict);
        command.Apply(item, actor.Subject, clock.GetUtcNow(), policies.SingleOrDefault());
        await repository.SaveAsync(ct);
        return new(item.Id, item.Version);
    }
}
