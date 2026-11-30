using BankSphere.AI.Application;
using BankSphere.AI.Contracts;

namespace BankSphere.AI.Orchestration;

public static class InvestigationRouter
{
    public static InvestigationRoute Choose(ConcurrentEvidence evidence, FraudAnalysisDraft? assessment)
    {
        if (evidence.Unavailable.Count != 0 || assessment is null || assessment.Findings.Contains(FraudFinding.MissingHistory))
            return InvestigationRoute.MissingEvidence;
        if (assessment.Findings.Contains(FraudFinding.CustomerRiskFlag))
            return InvestigationRoute.EnhancedCompliance;
        return assessment.RiskLevel != FraudRiskLevel.Low ? InvestigationRoute.ManualEscalation : InvestigationRoute.Normal;
    }

    internal static InvestigationConclusion Conclusion(InvestigationRoute route) => route switch
    {
        InvestigationRoute.Normal => InvestigationConclusion.Normal,
        InvestigationRoute.EnhancedCompliance => InvestigationConclusion.EnhancedCompliance,
        InvestigationRoute.MissingEvidence => InvestigationConclusion.MissingEvidence,
        InvestigationRoute.ManualEscalation => InvestigationConclusion.ManualEscalation,
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };

    internal static InvestigationNextStep NextStep(InvestigationRoute route) => route switch
    {
        InvestigationRoute.Normal => InvestigationNextStep.StandardReview,
        InvestigationRoute.EnhancedCompliance => InvestigationNextStep.ComplianceOfficerReview,
        InvestigationRoute.MissingEvidence => InvestigationNextStep.ResolveEvidenceGaps,
        InvestigationRoute.ManualEscalation => InvestigationNextStep.EscalateToInvestigator,
        _ => throw new ArgumentOutOfRangeException(nameof(route))
    };
}
