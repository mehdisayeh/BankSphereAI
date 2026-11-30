using BankSphere.Compliance.Domain;

namespace BankSphere.Compliance.Application;

public sealed record ListComplianceCasesQuery(string? Search = null, Guid? CustomerId = null,
    ComplianceCaseType? Type = null, ComplianceStatus? Status = null, string? Jurisdiction = null,
    RiskClassification? Risk = null, DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null,
    DateTimeOffset? DueFromUtc = null, DateTimeOffset? DueToUtc = null, string? ComplianceOfficerId = null,
    int PageNumber = 1, int PageSize = 25, string Sort = "date", bool Descending = true);
