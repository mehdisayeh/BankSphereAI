using BankSphere.AI.Contracts;

namespace BankSphere.AI.Agents;

public abstract record InvestigationAgentDefinition(string Name, string Instructions);

public sealed record FraudAnalysisAgent() : InvestigationAgentDefinition(nameof(FraudAnalysisAgent),
    "Review only the supplied synthetic transaction and its comparison history. Confirm the verified transaction conclusion.");

public sealed record ComplianceAgent() : InvestigationAgentDefinition(nameof(ComplianceAgent),
    "Review only the supplied recorded KYC and risk indicators against the policy. Do not infer sanctions or certify regulatory compliance.");

public sealed record EvidenceReviewerAgent() : InvestigationAgentDefinition(nameof(EvidenceReviewerAgent),
    "Review the supplied evidence index and availability of sources. An unavailable source is an evidence gap.");

public sealed record SupervisorAgent() : InvestigationAgentDefinition(nameof(SupervisorAgent),
    "Check the supplied stage outcomes and restate the server-selected route. You cannot change access policies, routing, or approval requirements.");

public sealed record InvestigationReportAgent() : InvestigationAgentDefinition(nameof(InvestigationReportAgent),
    "Prepare the structured report disposition using only the verified findings and stage outcomes. Cite the supplied evidence; leave approval to a human.");

public static class InvestigationAgentDefinitions
{
    public static InvestigationAgentDefinition Get(InvestigationStage stage) => stage switch
    {
        InvestigationStage.Transaction => new FraudAnalysisAgent(),
        InvestigationStage.Compliance => new ComplianceAgent(),
        InvestigationStage.Evidence => new EvidenceReviewerAgent(),
        InvestigationStage.Supervisor => new SupervisorAgent(),
        InvestigationStage.Report => new InvestigationReportAgent(),
        _ => throw new ArgumentOutOfRangeException(nameof(stage))
    };
}
