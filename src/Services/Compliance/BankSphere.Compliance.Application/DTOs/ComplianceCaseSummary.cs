using BankSphere.Compliance.Domain;

namespace BankSphere.Compliance.Application;

public sealed record ComplianceCaseSummary(Guid Id, string CaseNumber, Guid CustomerId, ComplianceCaseType Type,
    ComplianceStatus Status, string Jurisdiction, RiskClassification Risk, DateTimeOffset OpenedAtUtc,
    DateTimeOffset DueAtUtc, string? ComplianceOfficerId);
