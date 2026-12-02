using BankSphere.Accounts.Domain;
using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Application;

public interface IAccountRepository
{
    Task AddAsync(BankAccount account, CancellationToken cancellationToken);
    Task<BankAccount?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<AccountBalanceSnapshot?> FindBalanceAsync(Guid id, CancellationToken cancellationToken);
    Task SaveAsync(CancellationToken cancellationToken);
    Task<Page<AccountSummary>> ListAsync(ListAccountsQuery request, IReadOnlyCollection<Guid> readableIds,
        Currency? currency, Guid? customerId, DateTimeOffset now, CancellationToken cancellationToken);
}
