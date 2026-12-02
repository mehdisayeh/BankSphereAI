using System.Linq.Expressions;
using BankSphere.CreditAssessment.Application;
using BankSphere.CreditAssessment.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.CreditAssessment.Infrastructure;

public sealed class CreditApplicationRepository(CreditAssessmentDbContext context) : ICreditApplicationRepository
{
    public Task<CreditApplication?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Applications.AsSplitQuery().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public async Task SaveAsync(CancellationToken cancellationToken) => await context.SaveChangesAsync(cancellationToken);

    public async Task AddAsync(CreditApplication application, CancellationToken cancellationToken)
    {
        context.Applications.Add(application);
        await context.SaveChangesAsync(cancellationToken);
    }
    public Task<CreditStatus?> StatusAsync(Guid id, CancellationToken cancellationToken) =>
        context.Applications.AsNoTracking().Where(value => value.Id == id).Select(value => new CreditStatus(value.Id, value.ApplicationNumber,
            value.CustomerId, value.Status, value.LoanProductId, value.LoanPurpose, value.RequestedAmount.Amount, value.RequestedAmount.Currency.Code,
            value.RequestedTermMonths, value.SubmittedAtUtc, value.ReviewedAtUtc, value.AssignedCreditOfficerId, value.Version)).SingleOrDefaultAsync(cancellationToken);

    public async Task<Page<CreditApplicationSummary>> ListAsync(ListCreditApplicationsQuery request,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var ids = readableIds.ToArray();
        var query = context.Applications.AsNoTracking().Where(value => ids.Contains(value.Id));
        if (customerScope is { } scope) query = query.Where(value => value.CustomerId == scope);
        if (request.CustomerId is { } customer && customer != customerScope)
            query = query.Where(value => value.CustomerId == customer);
        if (request.Status is { } status) query = query.Where(value => value.Status == status);
        if (request.LoanProductId is { } product) query = query.Where(value => value.LoanProductId == product);
        if (request.LoanPurpose is { } purpose) query = query.Where(value => value.LoanPurpose == purpose);
        if (request.MinAmount is { } min) query = query.Where(value => value.RequestedAmount.Amount >= min);
        if (request.MaxAmount is { } max) query = query.Where(value => value.RequestedAmount.Amount <= max);
        if (request.Currency is { } code)
        {
            var currency = new Currency(code);
            query = query.Where(value => value.RequestedAmount.Currency == currency);
        }
        if (request.FromUtc is { } from) query = query.Where(value => value.SubmittedAtUtc >= from);
        if (request.ToUtc is { } to) query = query.Where(value => value.SubmittedAtUtc <= to);
        if (request.AssignedCreditOfficerId is { } officer)
            query = query.Where(value => value.AssignedCreditOfficerId == officer);
        if (request.Search is { Length: > 0 } search)
        {
            query = Guid.TryParse(search, out var id)
                ? query.Where(value => value.Id == id)
                : query.Where(value => value.ApplicationNumber.StartsWith(search));
        }

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var ordered = request.Sort switch
        {
            "applicationNumber" => Order(value => value.ApplicationNumber),
            "status" => Order(value => value.Status),
            "loanProductId" => Order(value => value.LoanProductId),
            "amount" => Order(value => value.RequestedAmount.Amount),
            "currency" => Order(value => value.RequestedAmount.Currency),
            "termMonths" => Order(value => value.RequestedTermMonths),
            _ => Order(value => value.SubmittedAtUtc)
        };
        var items = await ordered.ThenBy(value => value.Id).Skip(offset).Take(request.PageSize)
            .Select(value => new CreditApplicationSummary(value.Id, value.ApplicationNumber, value.CustomerId,
                value.LoanProductId, value.LoanPurpose, value.RequestedAmount.Amount, value.RequestedAmount.Currency.Code,
                value.RequestedTermMonths, value.Status, value.SubmittedAtUtc, value.AssignedCreditOfficerId))
            .ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);

        IOrderedQueryable<CreditApplication> Order<TKey>(Expression<Func<CreditApplication, TKey>> key) =>
            request.Descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }
}
