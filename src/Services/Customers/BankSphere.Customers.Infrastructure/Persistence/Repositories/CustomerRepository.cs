using BankSphere.Customers.Application;
using BankSphere.Customers.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Customers.Infrastructure;

public sealed class CustomerRepository(CustomersDbContext context) : ICustomerRepository
{
    public async Task AddAsync(Customer customer, CancellationToken cancellationToken)
    {
        context.Customers.Add(customer);
        await context.SaveChangesAsync(cancellationToken);
    }
    public Task<Customer?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Customers.AsSplitQuery().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
    public async Task SaveAsync(CancellationToken cancellationToken) => await context.SaveChangesAsync(cancellationToken);
    public Task<CustomerEligibility?> EligibilityAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken) =>
        context.Customers.AsNoTracking().Where(value => value.Id == id)
            .Select(value => new CustomerEligibility(value.Id, true, value.Status == CustomerStatus.Active
                && value.KycStatus == KycStatus.Verified && value.KycNextReviewAtUtc > now, value.Version))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<Page<CustomerSummary>> ListAsync(ListCustomersQuery request, IReadOnlyCollection<Guid> readableIds,
        CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var query = context.Customers.AsNoTracking().Where(customer => readableIds.Contains(customer.Id));
        if (request.Type is { } type) query = query.Where(customer => customer.Type == type);
        if (request.Segment is { } segment) query = query.Where(customer => customer.Segment == segment);
        if (request.Status is { } status) query = query.Where(customer => customer.Status == status);
        if (request.KycStatus is { } kycStatus) query = query.Where(customer => customer.KycStatus == kycStatus);
        if (request.Search is { Length: > 0 } search)
        {
            query = query.Where(customer => customer.CustomerNumber.StartsWith(search)
                || (customer.Individual != null && ((customer.Individual.LegalFirstName + " " + customer.Individual.LegalLastName).Contains(search)
                    || (customer.Individual.PreferredName != null && customer.Individual.PreferredName.Contains(search))))
                || (customer.Corporate != null && customer.Corporate.RegisteredBusinessName.Contains(search))
                || customer.Contacts.Any(contact => (contact.Type == "email" || contact.Type == "phone") && contact.Value == search));
        }

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var summaries = query.Select(customer => new
        {
            customer.Id,
            customer.CustomerNumber,
            DisplayName = customer.Corporate != null ? customer.Corporate.RegisteredBusinessName
                : customer.Individual!.LegalFirstName + " " + customer.Individual.LegalLastName,
            customer.Type,
            customer.Segment,
            customer.Status,
            customer.KycStatus
        });
        var ordered = request.Sort switch
        {
            "name" => request.Descending ? summaries.OrderByDescending(row => row.DisplayName) : summaries.OrderBy(row => row.DisplayName),
            "type" => request.Descending ? summaries.OrderByDescending(row => row.Type) : summaries.OrderBy(row => row.Type),
            "segment" => request.Descending ? summaries.OrderByDescending(row => row.Segment) : summaries.OrderBy(row => row.Segment),
            "status" => request.Descending ? summaries.OrderByDescending(row => row.Status) : summaries.OrderBy(row => row.Status),
            "kycStatus" => request.Descending ? summaries.OrderByDescending(row => row.KycStatus) : summaries.OrderBy(row => row.KycStatus),
            _ => request.Descending ? summaries.OrderByDescending(row => row.CustomerNumber) : summaries.OrderBy(row => row.CustomerNumber)
        };
        var items = await ordered.ThenBy(summary => summary.Id).Skip(offset).Take(request.PageSize)
            .Select(row => new CustomerSummary(row.Id, row.CustomerNumber, row.DisplayName, row.Type, row.Segment, row.Status, row.KycStatus))
            .ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);
    }
}
