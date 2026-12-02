using BankSphere.Accounts.Application;
using BankSphere.Accounts.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Accounts.Infrastructure;

public sealed class AccountRepository(AccountsDbContext context) : IAccountRepository
{
    public async Task AddAsync(BankAccount account, CancellationToken cancellationToken)
    {
        context.Accounts.Add(account);
        await context.SaveChangesAsync(cancellationToken);
    }
    public Task<BankAccount?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Accounts.AsSplitQuery().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);

    public Task SaveAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);

    public async Task<AccountBalanceSnapshot?> FindBalanceAsync(Guid id, CancellationToken cancellationToken) =>
        (await context.Set<AccountBalanceProjection>().AsNoTracking()
            .SingleOrDefaultAsync(value => value.AccountId == id, cancellationToken))?.Snapshot;

    public async Task<Page<AccountSummary>> ListAsync(ListAccountsQuery request, IReadOnlyCollection<Guid> readableIds,
        Currency? currency, Guid? customerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var query = context.Accounts.AsNoTracking().Where(account => readableIds.Contains(account.Id));
        if (customerId is { } owner)
            query = query.Where(account => account.Ownerships.Any(link => link.CustomerId == owner &&
                link.StartDateUtc <= now && (link.EndDateUtc == null || link.EndDateUtc > now)));
        if (request.Type is { } type) query = query.Where(account => account.Type == type);
        if (request.ProductCode is { } product) query = query.Where(account => account.ProductCode == product);
        if (currency is not null) query = query.Where(account => account.Currency == currency);
        if (request.Status is { } status) query = query.Where(account => account.Status == status);
        if (request.Search is { Length: > 0 } search)
        {
            var accountId = Guid.TryParse(search, out var id) ? (Guid?)id : null;
            var iban = ParseIban(search);
            var bic = search.Length is 8 or 11 ? search.ToUpperInvariant() : null;
            query = query.Where(account => account.AccountNumber.StartsWith(search)
                || (accountId.HasValue && account.Id == accountId)
                || (iban != null && account.Iban == iban)
                || (bic != null && account.Bic == bic));
        }

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var ordered = request.Sort switch
        {
            "productCode" => Order(account => account.ProductCode),
            "type" => Order(account => account.Type),
            "currency" => Order(account => account.Currency),
            "status" => Order(account => account.Status),
            "openedAt" => Order(account => account.OpeningDateUtc),
            _ => Order(account => account.AccountNumber)
        };
        var items = await ordered.ThenBy(account => account.Id).Skip(offset).Take(request.PageSize)
            .Select(account => new AccountSummary(account.Id, account.AccountNumber, account.Iban == null ? null : account.Iban.Value,
                account.Bic, account.ProductCode, account.ProductName, account.Type, account.Currency.Code, account.Status,
                customerId == null ? null : account.Ownerships
                    .Where(link => link.CustomerId == customerId && link.StartDateUtc <= now && (link.EndDateUtc == null || link.EndDateUtc > now))
                    .OrderByDescending(link => link.StartDateUtc).ThenBy(link => link.Id)
                    .Select(link => (OwnershipType?)link.Type).FirstOrDefault(), account.Version))
            .ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);

        IOrderedQueryable<BankAccount> Order<TKey>(System.Linq.Expressions.Expression<Func<BankAccount, TKey>> key) =>
            request.Descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }

    private static Iban? ParseIban(string search)
    {
        var compact = search.Replace(" ", "", StringComparison.Ordinal);
        if (compact.Length is < 15 or > 34 || !char.IsAsciiLetter(compact[0]) || !char.IsAsciiLetter(compact[1]))
            return null;
        try { return new Iban(compact); }
        catch (BusinessException) { return null; }
    }
}
