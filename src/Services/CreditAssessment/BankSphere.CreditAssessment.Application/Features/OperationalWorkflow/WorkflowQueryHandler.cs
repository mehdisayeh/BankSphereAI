using BankSphere.CreditAssessment.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.CreditAssessment.Application;

public sealed record CreditApplicationDetails(Guid Id, string ApplicationNumber, Guid CustomerId, string LoanProductId,
    string LoanPurpose, Money RequestedAmount, int RequestedTermMonths, CreditApplicationStatus Status,
    ApplicantFinancialProfile Financial, string SubmissionChannel, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc,
    DateTimeOffset? SubmittedAtUtc, DateTimeOffset? ReviewedAtUtc, string? AssignedCreditOfficerId, long Version,
    IReadOnlyList<IncomeSource> IncomeSources, IReadOnlyList<ExistingDebt> ExistingDebts,
    IReadOnlyList<FinancialObligation> Obligations, IReadOnlyList<CollateralReference> Collateral,
    IReadOnlyList<CreditDocumentReference> Documents, IReadOnlyList<Domain.CreditAssessment> Assessments,
    IReadOnlyList<CreditRecommendation> Recommendations, IReadOnlyList<CreditReviewRequest> ReviewRequests,
    IReadOnlyList<CreditDecisionHistory> DecisionHistory, IReadOnlyList<CreditStatusChange> StatusHistory);

public sealed class WorkflowQueryHandler(ICreditApplicationRepository repository)
{
    public async Task<CreditApplicationDetails> Handle(Guid id, CancellationToken ct)
    {
        var item = await repository.FindAsync(Guard.Id(id, "Application"), ct)
            ?? throw new BusinessException("credit.not_found", "Application does not exist.", FailureKind.NotFound);
        return new(item.Id, item.ApplicationNumber, item.CustomerId, item.LoanProductId, item.LoanPurpose,
            item.RequestedAmount, item.RequestedTermMonths, item.Status, item.Financial, item.SubmissionChannel,
            item.CreatedAtUtc, item.UpdatedAtUtc, item.SubmittedAtUtc, item.ReviewedAtUtc, item.AssignedCreditOfficerId, item.Version,
            item.IncomeSources.OrderBy(x => x.Id).ToArray(), item.ExistingDebts.OrderBy(x => x.Id).ToArray(),
            item.Obligations.OrderBy(x => x.Id).ToArray(), item.Collateral.OrderBy(x => x.Id).ToArray(),
            item.Documents.OrderBy(x => x.AddedAtUtc).ThenBy(x => x.Id).ToArray(),
            item.Assessments.OrderBy(x => x.AssessedAtUtc).ThenBy(x => x.Id).ToArray(),
            item.Recommendations.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray(),
            item.ReviewRequests.OrderBy(x => x.RequestedAtUtc).ThenBy(x => x.Id).ToArray(),
            item.DecisionHistory.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray(),
            item.StatusHistory.OrderBy(x => x.AtUtc).ThenBy(x => x.Id).ToArray());
    }
}
