using BankSphere.SharedKernel;

namespace BankSphere.Transactions.Application;

public sealed class ListTransactionsHandler(ITransactionRepository repository)
{
    public Task<Page<TransactionSummary>> Handle(ListTransactionsQuery query, IReadOnlyCollection<Guid> readableIds,
        Guid? customerId, CancellationToken cancellationToken) =>
        repository.ListAsync(Validate(query), readableIds, customerId, cancellationToken);

    public Task<Page<TransactionDetails>> ByAccountAsync(ListTransactionsQuery query, IReadOnlyCollection<Guid> readableIds,
        Guid accountId, CancellationToken cancellationToken) =>
        repository.ByAccountAsync(Validate(query), readableIds, accountId, cancellationToken);

    private static ListTransactionsQuery Validate(ListTransactionsQuery query)
    {
        new PageRequest(query.PageNumber, query.PageSize).Validate();
        Guard.Against(query.Sort is not ("date" or "amount" or "type" or "direction" or "status" or "currency" or "externalReference"),
            "pagination.sort", "Sort must be date, amount, type, direction, status, currency or externalReference.");
        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 100, "transaction.search", "Search must be at most 100 characters.");
        if (query.AccountId is { } accountId) Guard.Id(accountId, "Account");
        if (query.CustomerId is { } customerId) Guard.Id(customerId, "Customer");
        if (query.Type is { } type) Guard.Defined(type);
        if (query.Direction is { } direction) Guard.Defined(direction);
        if (query.Status is { } status) Guard.Defined(status);
        if (query.FromUtc is { } from) Guard.Utc(from);
        if (query.ToUtc is { } to) Guard.Utc(to);
        Guard.Against(query.FromUtc > query.ToUtc, "transaction.date_filter", "From must precede to.");
        if (query.MinAmount is { } min) ValidateAmount(min);
        if (query.MaxAmount is { } max) ValidateAmount(max);
        Guard.Against(query.MinAmount > query.MaxAmount, "transaction.amount_filter", "Minimum amount must not exceed maximum amount.");
        return query with { Search = search, Currency = query.Currency is null ? null : new Currency(query.Currency.Trim()).Code };
    }

    private static void ValidateAmount(decimal amount) =>
        Guard.Against(amount < 0 || amount > 999999999999999.9999m || decimal.Round(amount, 4) != amount,
            "transaction.amount_filter", "Amount bounds must be nonnegative and fit decimal(19,4).");
}
