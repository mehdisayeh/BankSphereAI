using BankSphere.Transactions.Application;
using BankSphere.Transactions.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public sealed class TransactionRepository(TransactionsDbContext context) : ITransactionRepository
{
    public async Task AddAsync(BankingTransaction transaction, CancellationToken cancellationToken)
    {
        context.Transactions.Add(transaction);
        await context.SaveChangesAsync(cancellationToken);
    }
    public Task<BankingTransaction?> FindByExternalReferenceAsync(Guid accountId, Guid customerId, string source, string reference, CancellationToken cancellationToken) =>
        context.Transactions.AsNoTracking().AsSplitQuery().SingleOrDefaultAsync(value => value.AccountId == accountId && value.CustomerId == customerId
            && value.Source == source && value.ExternalTransactionReference == reference, cancellationToken);
    public Task<TransactionDetails?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Details(context.Transactions.Where(value => value.Id == id)).SingleOrDefaultAsync(cancellationToken);
    private static IQueryable<TransactionDetails> Details(IQueryable<BankingTransaction> query) => query.AsNoTracking().Select(value =>
        new TransactionDetails(value.Id, value.AccountId, value.CustomerId, value.ExternalTransactionReference, value.Type, value.Status,
            value.Direction, value.Amount.Amount, value.Amount.Currency.Code, value.TransactionDateUtc, value.Source, value.SimulatorBatchId, value.SimulationScenarioId, value.IsSynthetic));
    public Task<Page<TransactionSummary>> ListAsync(ListTransactionsQuery request, IReadOnlyCollection<Guid> readableIds,
        Guid? customerId, CancellationToken cancellationToken) =>
        ReadPageAsync(request, readableIds, null, customerId, query => query.Select(value =>
            new TransactionSummary(value.Id, value.AccountId, value.CustomerId, value.ExternalTransactionReference,
                value.Type, value.Direction, value.Amount.Amount, value.Amount.Currency.Code, value.Status,
                value.TransactionDateUtc)), cancellationToken);

    public Task<Page<TransactionDetails>> ByAccountAsync(ListTransactionsQuery request, IReadOnlyCollection<Guid> readableIds,
        Guid accountId, CancellationToken cancellationToken) =>
        ReadPageAsync(request, readableIds, accountId, null, Details, cancellationToken);

    private async Task<Page<T>> ReadPageAsync<T>(ListTransactionsQuery request, IReadOnlyCollection<Guid> readableIds,
        Guid? accountScope, Guid? customerScope, Func<IQueryable<BankingTransaction>, IQueryable<T>> project,
        CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var ids = readableIds.ToArray();
        var query = context.Transactions.AsNoTracking().Where(value => ids.Contains(value.Id));
        if (accountScope is { } accountId) query = query.Where(value => value.AccountId == accountId);
        if (customerScope is { } customerId) query = query.Where(value => value.CustomerId == customerId);
        if (request.AccountId is { } account) query = query.Where(value => value.AccountId == account);
        if (request.CustomerId is { } customer) query = query.Where(value => value.CustomerId == customer);
        if (request.Search is { Length: > 0 } search)
        {
            // The persisted internal transaction identifier is a UUID.
            Guid? transactionId = Guid.TryParse(search, out var id) ? id : null;
            query = query.Where(value => value.Id == transactionId || value.ExternalTransactionReference.StartsWith(search));
        }
        if (request.Type is { } type) query = query.Where(value => value.Type == type);
        if (request.Direction is { } direction) query = query.Where(value => value.Direction == direction);
        if (request.Status is { } status) query = query.Where(value => value.Status == status);
        if (request.Currency is { } code)
        {
            var currency = new Currency(code);
            query = query.Where(value => value.Amount.Currency == currency);
        }
        if (request.MinAmount is { } min) query = query.Where(value => value.Amount.Amount >= min);
        if (request.MaxAmount is { } max) query = query.Where(value => value.Amount.Amount <= max);
        if (request.FromUtc is { } from) query = query.Where(value => value.TransactionDateUtc >= from);
        if (request.ToUtc is { } to) query = query.Where(value => value.TransactionDateUtc <= to);

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var ordered = request.Sort switch
        {
            "amount" => Order(value => value.Amount.Amount),
            "type" => Order(value => value.Type),
            "direction" => Order(value => value.Direction),
            "status" => Order(value => value.Status),
            "currency" => Order(value => value.Amount.Currency),
            "externalReference" => Order(value => value.ExternalTransactionReference),
            _ => Order(value => value.TransactionDateUtc)
        };
        var items = await project(ordered.ThenBy(value => value.Id).Skip(offset)
            .Take(request.PageSize)).ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);

        IOrderedQueryable<BankingTransaction> Order<TKey>(System.Linq.Expressions.Expression<Func<BankingTransaction, TKey>> key) =>
            request.Descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }
}
