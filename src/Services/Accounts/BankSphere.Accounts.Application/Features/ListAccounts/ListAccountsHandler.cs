using BankSphere.SharedKernel;

namespace BankSphere.Accounts.Application;

public sealed class ListAccountsHandler(IAccountRepository repository, ICustomerEligibilityGateway customers, TimeProvider clock)
{
    public async Task<Page<AccountSummary>?> Handle(ListAccountsQuery query, IReadOnlyCollection<Guid> readableIds,
        Guid? customerId, CancellationToken cancellationToken)
    {
        Guard.Against(query.PageNumber is < 1 or > 100000 || query.PageSize is < 1 or > 100,
            "pagination.invalid", "Page must be 1..100000 and page size must be 1..100.");
        Guard.Against(query.Sort is not ("accountNumber" or "productCode" or "type" or "currency" or "status" or "openedAt"),
            "pagination.sort", "Sort must be accountNumber, productCode, type, currency, status or openedAt.");
        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 64, "account.search", "Search must be at most 64 characters.");
        var productCode = query.ProductCode is null ? null : Guard.Text(query.ProductCode, "Product code");
        var currency = query.Currency is null ? null : new Currency(query.Currency.Trim());
        if (query.Type is { } type) Guard.Defined(type);
        if (query.Status is { } status) Guard.Defined(status);

        if (customerId is { } id && !await customers.ExistsAsync(id, cancellationToken))
            return null;

        return await repository.ListAsync(query with { Search = search, ProductCode = productCode }, readableIds,
            currency, customerId, clock.GetUtcNow(), cancellationToken);
    }
}
