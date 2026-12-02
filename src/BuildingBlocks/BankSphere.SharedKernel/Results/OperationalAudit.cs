namespace BankSphere.SharedKernel;

public sealed record OperationalAuditEntry(Guid Id, string ActorId, string Domain, string Action,
    string EntityType, Guid EntityId, DateTimeOffset OccurredAtUtc, string Outcome, string CorrelationId,
    string? PreviousState, string? ResultingState);

public sealed record OperationalAuditCommand(string Actor, string Domain, string EntityType, string Action, string Correlation);

public sealed record OperationalAuditQuery(string? Actor, Guid? Entity, string? Action, DateTimeOffset? From,
    DateTimeOffset? To, string? Outcome, string? Correlation, int Offset, int Limit);

public sealed record OperationalAuditPage(IReadOnlyList<OperationalAuditEntry> Items, int? NextOffset);

public interface IOperationalAuditStore
{
    void SetAuditCommand(OperationalAuditCommand command);
    Task<OperationalAuditPage> ReadAuditAsync(IReadOnlyCollection<Guid> ids, OperationalAuditQuery filter, CancellationToken token);
}
