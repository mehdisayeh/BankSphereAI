using BankSphere.FraudInvestigation.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.FraudInvestigation.Application;

public abstract record WorkflowCommand(long ExpectedVersion)
{
    internal abstract string Policy { get; }
    internal abstract void Apply(FraudCase item, string actor, DateTimeOffset now);
}

public sealed record AssignInvestigator(string Investigator, string Team, string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.AssignInvestigator(Investigator, Team, now, actor, Guard.Text(Reason, "Reason", 2000));
}

public sealed record AddInvestigationNote(string Content, string Visibility, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.AddNote(actor, Content, Visibility, now);
}

public sealed record EscalateInvestigation(string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.EscalateInvestigation(actor, Reason, now);
}

public sealed record ResolveInvestigation(string Code, string Summary, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.ResolveInvestigation(Code, Summary, actor, now);
}

public sealed record CloseInvestigation(string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.CloseInvestigation(actor, Reason, now);
}

public sealed record ReopenInvestigation(string Reason, long ExpectedVersion) : WorkflowCommand(ExpectedVersion)
{
    public const string RequiredPolicy = "banking-operator";
    internal override string Policy => RequiredPolicy;
    internal override void Apply(FraudCase item, string actor, DateTimeOffset now) =>
        item.ReopenInvestigation(actor, Reason, now);
}

public sealed record WorkflowUpdated(Guid Id, long Version);

public sealed class WorkflowCommandHandler(IFraudCaseRepository repository, TimeProvider clock)
{
    public async Task<WorkflowUpdated> Handle(Guid id, WorkflowCommand command, RequestActor actor, CancellationToken ct)
    {
        actor.Require(command.Policy);
        Guard.Against(command.ExpectedVersion < 1, "fraud.expected_version", "Expected version must be positive.");
        var item = await repository.FindAsync(Guard.Id(id, "Resource"), ct)
            ?? throw new BusinessException("fraud.not_found", "Resource does not exist.", FailureKind.NotFound);
        Guard.Against(item.Version != command.ExpectedVersion, "fraud.version",
            "The resource changed; reload and retry.", FailureKind.Conflict);
        command.Apply(item, actor.Subject, clock.GetUtcNow());
        await repository.SaveAsync(ct);
        return new(item.Id, item.Version);
    }
}
