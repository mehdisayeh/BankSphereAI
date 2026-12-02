using BankSphere.CreditAssessment.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.CreditAssessment.Application;

public sealed record CreditFactorInput(string Code, string Rationale, string EvidenceReference);

internal static class CreditAssessmentInput
{
    internal static Domain.CreditAssessment Evaluate(CreditApplication item, ICreditAssessmentPolicy? policy,
        IReadOnlyList<CreditFactorInput>? factors, string actor, DateTimeOffset now)
    {
        if (policy is null)
            throw new BusinessException("credit.policy_unavailable", "No assessment policy is configured.", FailureKind.Conflict);
        item.RequireAssignedOfficer(actor);
        if (factors is null || factors.Count is < 1 or > 100)
            throw new BusinessException("credit.factors", "Provide 1 to 100 evidenced risk factors.");
        return Domain.CreditAssessment.Evaluate(item.Financial, policy, actor, factors.Select(factor =>
        {
            Guard.Against(factor is null || !item.Documents.Any(document => document.ProtectedReference == factor.EvidenceReference),
                "credit.evidence", "Each factor must reference an attached document.");
            return new CreditRiskFactor(Guid.NewGuid(), factor!.Code, factor.Rationale, factor.EvidenceReference);
        }), now);
    }
}
