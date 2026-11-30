using BankSphere.SharedKernel;
using BankSphere.Transactions.Domain;

namespace BankSphere.Transactions.Application;

public interface ITransactionRepository
{
    Task<BankingTransaction?> FindByExternalReferenceAsync(Guid accountId, Guid customerId, string source, string reference, CancellationToken cancellationToken);
    Task AddAsync(BankingTransaction transaction, CancellationToken cancellationToken);
    Task<TransactionDetails?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<Page<TransactionSummary>> ListAsync(ListTransactionsQuery request, IReadOnlyCollection<Guid> readableIds,
        Guid? customerId, CancellationToken cancellationToken);
    Task<Page<TransactionDetails>> ByAccountAsync(ListTransactionsQuery request, IReadOnlyCollection<Guid> readableIds,
        Guid accountId, CancellationToken cancellationToken);
}
