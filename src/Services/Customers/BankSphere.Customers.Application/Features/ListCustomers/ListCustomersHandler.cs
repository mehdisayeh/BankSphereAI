using BankSphere.SharedKernel;

namespace BankSphere.Customers.Application;

public sealed class ListCustomersHandler(ICustomerRepository repository)
{
    public Task<Page<CustomerSummary>> Handle(ListCustomersQuery query, IReadOnlyCollection<Guid> readableIds,
        CancellationToken cancellationToken)
    {
        Guard.Against(query.PageNumber is < 1 or > 100000 || query.PageSize is < 1 or > 100,
            "pagination.invalid", "Page must be 1..100000 and page size must be 1..100.");
        Guard.Against(query.Sort is not ("customerNumber" or "name" or "type" or "segment" or "status" or "kycStatus"),
            "pagination.sort", "Sort must be customerNumber, name, type, segment, status or kycStatus.");
        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 254, "customer.search", "Search must be at most 254 characters.");
        if (query.Type is { } type) Guard.Defined(type);
        if (query.Segment is { } segment) Guard.Defined(segment);
        if (query.Status is { } status) Guard.Defined(status);
        if (query.KycStatus is { } kycStatus) Guard.Defined(kycStatus);
        return repository.ListAsync(query with { Search = search }, readableIds, cancellationToken);
    }
}
