using BankSphere.AI.Contracts;

namespace BankSphere.AI.Application;

public sealed record FraudTransaction(Guid Id, Guid CustomerId, Guid AccountId, decimal Amount, string Currency,
    DateTimeOffset TransactionDateUtc, bool IsSynthetic);
public sealed record FraudHistoryItem(Guid Id, decimal Amount, DateTimeOffset OccurredAtUtc);
public sealed record FraudHistory(Guid TransactionId, Guid CustomerId, IReadOnlyList<FraudHistoryItem> Items,
    bool HasBeneficiary, bool BeneficiaryPreviouslySeen, Guid? PriorBeneficiaryTransactionId);
public sealed record FraudCustomerRisk(Guid CustomerId, string KycStatus, Guid? RiskProfileId, string? RiskLevel,
    DateTimeOffset? ReassessAtUtc);
public sealed record FraudIndicator(Guid Id, string Severity);
public sealed record FraudCaseEvidence(Guid CaseId, Guid TransactionId, Guid CustomerId, Guid AccountId, long CaseVersion,
    IReadOnlyList<Guid> AttachedEvidenceIds, IReadOnlyList<FraudIndicator> Indicators);

public interface IFraudReadGateway
{
    Task<FraudTransaction> GetTransactionDetailsAsync(Guid transactionId, CancellationToken cancellationToken);
    Task<FraudHistory> GetCustomerTransactionHistoryAsync(Guid transactionId, CancellationToken cancellationToken);
    Task<FraudCustomerRisk> GetCustomerRiskProfileAsync(Guid customerId, CancellationToken cancellationToken);
    Task<FraudCaseEvidence> GetFraudCaseEvidenceAsync(Guid caseId, CancellationToken cancellationToken);
}

public interface IFraudAnalysisStore
{
    Task<FraudAnalysisResult?> GetAsync(Guid caseId, CancellationToken cancellationToken);
    Task SaveAsync(FraudAnalysisResult analysis, CancellationToken cancellationToken);
}

public interface IFraudAnalysisRunner
{
    Task<FraudModelAnalysis> AnalyzeAsync(FraudAnalysisContext context, CancellationToken cancellationToken);
}

public sealed record FraudModelAnalysis(FraudAnalysisDraft Draft, string ModelVersion);
