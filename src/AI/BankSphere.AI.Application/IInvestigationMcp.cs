using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public interface IInvestigationMcp
{
    Task<FraudTransaction> TransactionAsync(Guid caseId, CancellationToken token);
    Task<FraudCustomerRisk> RiskAsync(Guid caseId, Guid customerId, CancellationToken token);
    Task<FraudCaseEvidence> EvidenceAsync(Guid caseId, CancellationToken token);
    Task<IReadOnlyList<KnowledgeSearchHit>> SearchAsync(string query, CancellationToken token);
}
