using BankSphere.Transactions.Domain;

namespace BankSphere.Transactions.Application;

public sealed record ListTransactionsQuery(string? Search = null, Guid? AccountId = null, Guid? CustomerId = null,
    TransactionType? Type = null, TransactionDirection? Direction = null, TransactionStatus? Status = null,
    string? Currency = null, decimal? MinAmount = null, decimal? MaxAmount = null, DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null, int PageNumber = 1, int PageSize = 25, string Sort = "date", bool Descending = true);
