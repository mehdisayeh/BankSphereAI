namespace BankSphere.AI.Application;

public sealed record ApprovalAuditFilter(string? Actor, Guid? Entity, string? Action, DateTimeOffset? From,
    DateTimeOffset? To, string? Correlation, int Offset, int Limit);

public sealed record ApprovalAuditEntry(Guid Id, string ActorId, string Domain, string Action, string EntityType,
    Guid EntityId, Guid CaseId, DateTimeOffset OccurredAtUtc, string Outcome, string CorrelationId,
    string PreviousState, string ResultingState);

public sealed record ApprovalAuditPage(IReadOnlyList<ApprovalAuditEntry> Items, int? NextOffset);

public interface IApprovalAuditRepository
{
    Task<ApprovalAuditPage> ReadAuditAsync(Guid[] caseIds, bool compliance, ApprovalAuditFilter filter, CancellationToken token);
}
