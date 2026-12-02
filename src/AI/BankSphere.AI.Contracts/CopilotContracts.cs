using System.Text.Json.Serialization;

namespace BankSphere.AI.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<CopilotEntityType>))]
public enum CopilotEntityType { Customer, Account, Transaction, FraudInvestigation, CreditApplication, ComplianceCase }

public sealed record CopilotRequest(CopilotEntityType? EntityType, Guid EntityId, string? Question);
public sealed record CopilotEvidence(CopilotEntityType EntityType, Guid EntityId, decimal Amount,
    string Currency, DateTimeOffset OccurredAtUtc);
public sealed record CopilotResult(string EvidenceStatus, string PolicyStatus, string Advisory,
    IReadOnlyList<string> SuggestedQuestions);
