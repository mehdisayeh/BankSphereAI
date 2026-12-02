namespace BankSphere.AI.Rag;

public sealed record KnowledgeAuditEntry(Guid Id, string ActorId, string Domain, string Action, string EntityType,
    Guid EntityId, DateTimeOffset OccurredAtUtc, string Outcome, string CorrelationId, string? PreviousState, string ResultingState);

public sealed record StoredKnowledgeAudit(KnowledgeAuditEntry Entry, IReadOnlyList<string> Policies,
    IReadOnlyList<string> PreviousPolicies);

public sealed record KnowledgeAuditFilter(string? Actor, Guid? Entity, string? Domain, string? EntityType,
    string? Action, DateTimeOffset? From, DateTimeOffset? To, string? Outcome, string? Correlation, int Offset, int Limit);

public sealed record KnowledgeAuditPage(IReadOnlyList<KnowledgeAuditEntry> Items, int? NextOffset);
