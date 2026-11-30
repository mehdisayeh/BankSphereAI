using BankSphere.Transactions.Domain;

namespace BankSphere.Transactions.Application;

public sealed record TransactionSummary(Guid Id, Guid AccountId, Guid CustomerId, string ExternalReference,
    TransactionType Type, TransactionDirection Direction, decimal Amount, string Currency, TransactionStatus Status,
    DateTimeOffset TransactionDateUtc);
