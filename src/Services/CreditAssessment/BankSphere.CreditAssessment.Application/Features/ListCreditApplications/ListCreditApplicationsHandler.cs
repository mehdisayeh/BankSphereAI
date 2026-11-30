using BankSphere.SharedKernel;

namespace BankSphere.CreditAssessment.Application;

public sealed class ListCreditApplicationsHandler(ICreditApplicationRepository repository)
{
    public Task<Page<CreditApplicationSummary>> Handle(ListCreditApplicationsQuery query,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken)
    {
        new PageRequest(query.PageNumber, query.PageSize).Validate();
        Guard.Against(query.Sort is not ("date" or "applicationNumber" or "status" or "loanProductId" or "amount" or "currency" or "termMonths"),
            "pagination.sort", "Sort must be date, applicationNumber, status, loanProductId, amount, currency or termMonths.");
        if (query.CustomerId is { } customer) Guard.Id(customer, "Customer");
        if (query.Status is { } status) Guard.Defined(status);
        if (query.MinAmount is { } min) ValidateAmount(min);
        if (query.MaxAmount is { } max) ValidateAmount(max);
        Guard.Against(query.MinAmount > query.MaxAmount, "credit.amount_filter", "Minimum amount must not exceed maximum amount.");
        if (query.FromUtc is { } from) Guard.Utc(from);
        if (query.ToUtc is { } to) Guard.Utc(to);
        Guard.Against(query.FromUtc > query.ToUtc, "credit.date_filter", "From must precede to.");
        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 100, "credit.search", "Search must be at most 100 characters.");

        return repository.ListAsync(query with
        {
            Search = search,
            LoanProductId = Filter(query.LoanProductId, "Loan product"),
            LoanPurpose = Filter(query.LoanPurpose, "Loan purpose"),
            AssignedCreditOfficerId = Filter(query.AssignedCreditOfficerId, "Credit officer"),
            Currency = query.Currency is null ? null : new Currency(query.Currency.Trim()).Code
        }, readableIds, customerScope, cancellationToken);
    }

    private static string? Filter(string? value, string name) => value is null ? null : Guard.Text(value.Trim(), name);

    private static void ValidateAmount(decimal amount) =>
        Guard.Against(amount < 0 || amount > 999999999999999.9999m || decimal.Round(amount, 4) != amount,
            "credit.amount_filter", "Amount bounds must be nonnegative and fit decimal(19,4).");
}
