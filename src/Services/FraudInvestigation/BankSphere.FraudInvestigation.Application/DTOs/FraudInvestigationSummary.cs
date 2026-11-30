using BankSphere.FraudInvestigation.Domain;

namespace BankSphere.FraudInvestigation.Application;

public sealed record FraudInvestigationSummary(Guid Id, string CaseNumber, Guid CustomerId, Guid AccountId,
    Guid TransactionId, InvestigationStatus Status, FraudSeverity Severity, int Priority, string CaseType,
    decimal RiskScore, string RiskLevel, string DetectionSource, DateTimeOffset CreatedAtUtc,
    DateTimeOffset ReviewDueAtUtc, string? AssignedInvestigatorId, string? AssignedTeamId, string? PendingReviewerId);
