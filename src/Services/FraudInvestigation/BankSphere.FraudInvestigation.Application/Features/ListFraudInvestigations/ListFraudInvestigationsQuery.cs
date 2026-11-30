using BankSphere.FraudInvestigation.Domain;

namespace BankSphere.FraudInvestigation.Application;

public sealed record ListFraudInvestigationsQuery(string? Search = null, Guid? CustomerId = null, Guid? AccountId = null,
    Guid? TransactionId = null, InvestigationStatus? Status = null, FraudSeverity? Severity = null,
    int? Priority = null, string? CaseType = null, string? DetectionSource = null, string? RiskLevel = null,
    DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null, string? AssignedInvestigatorId = null,
    string? ReviewerId = null, int PageNumber = 1, int PageSize = 25, string Sort = "date", bool Descending = true);
