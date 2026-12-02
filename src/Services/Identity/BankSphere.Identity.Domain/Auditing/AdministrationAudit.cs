namespace BankSphere.Identity.Domain;

public sealed record AdministrationAudit(Guid Id, Guid ActorId, Guid EntityId, string Action,
    DateTimeOffset OccurredAtUtc, string Outcome, string CorrelationId, string? PreviousState, string? ResultingState);
