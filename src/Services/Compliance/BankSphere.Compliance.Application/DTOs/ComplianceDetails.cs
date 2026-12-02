using BankSphere.Compliance.Domain;

namespace BankSphere.Compliance.Application;

public sealed record ComplianceDetails(Guid Id, string CaseNumber, Guid CustomerId, ComplianceCaseType Type, ComplianceStatus Status,
    RiskClassification Risk, string Jurisdiction, string Reason, DateTimeOffset DueAtUtc, string? Decision, string? Rationale, long Version)
{
    public string ScreeningSource { get; init; } = "";
    public string? OpenedBy { get; init; }
    public string? ComplianceOfficerId { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
    public DateTimeOffset OpenedAtUtc { get; init; }
    public DateTimeOffset? ReviewedAtUtc { get; init; }
    public DateTimeOffset? ClosedAtUtc { get; init; }
    public IReadOnlyList<KycReview> KycReviews { get; init; } = [];
    public IReadOnlyList<CustomerDueDiligence> DueDiligence { get; init; } = [];
    public IReadOnlyList<ScreeningResult> Screenings { get; init; } = [];
    public IReadOnlyList<ComplianceDocumentReference> Documents { get; init; } = [];
    public IReadOnlyList<ComplianceReviewHistory> ReviewHistory { get; init; } = [];
    public IReadOnlyList<RiskAssessmentFactor> RiskFactors { get; init; } = [];

    public static ComplianceDetails From(ComplianceCase value) => new(value.Id, value.CaseNumber, value.CustomerId, value.Type, value.Status,
        value.RiskClassification, value.RegulatoryJurisdiction, value.ReviewReason, value.DueAtUtc, value.Decision, value.DecisionRationale, value.Version)
        {
            ScreeningSource = value.ScreeningSource,
            OpenedBy = value.OpenedBy,
            ComplianceOfficerId = value.ComplianceOfficerId,
            OpenedAtUtc = value.OpenedAtUtc,
            UpdatedAtUtc = value.UpdatedAtUtc,
            ReviewedAtUtc = value.ReviewedAtUtc,
            ClosedAtUtc = value.ClosedAtUtc,
            KycReviews = value.KycReviews.OrderBy(x => x.ReviewedAtUtc).ThenBy(x => x.Id).ToArray(),
            DueDiligence = value.DueDiligence.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray(),
            Screenings = value.Screenings.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray(),
            Documents = value.Documents.OrderBy(x => x.AddedAtUtc).ThenBy(x => x.Id).ToArray(),
            ReviewHistory = value.ReviewHistory.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray(),
            RiskFactors = value.RiskFactors.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray()
        };
}
