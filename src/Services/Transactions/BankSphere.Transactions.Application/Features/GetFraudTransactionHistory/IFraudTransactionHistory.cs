namespace BankSphere.Transactions.Application;

public sealed record FraudHistoryItem(Guid Id, decimal Amount, DateTimeOffset OccurredAtUtc);

public sealed record FraudTransactionHistory(Guid TransactionId, Guid CustomerId, IReadOnlyList<FraudHistoryItem> Items,
    bool HasBeneficiary, bool BeneficiaryPreviouslySeen, Guid? PriorBeneficiaryTransactionId);

public interface IFraudTransactionHistory
{
    Task<FraudTransactionHistory?> GetAsync(Guid transactionId, CancellationToken cancellationToken);
}
