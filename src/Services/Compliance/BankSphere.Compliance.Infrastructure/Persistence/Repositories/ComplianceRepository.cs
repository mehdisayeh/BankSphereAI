using System.Linq.Expressions;
using BankSphere.Compliance.Application;
using BankSphere.Compliance.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Compliance.Infrastructure;

public sealed class ComplianceRepository(ComplianceDbContext context) : IComplianceRepository
{
    public async Task AddAsync(ComplianceCase complianceCase, CancellationToken cancellationToken)
    {
        context.Cases.Add(complianceCase);
        await context.SaveChangesAsync(cancellationToken);
    }
    public async Task SaveAsync(CancellationToken cancellationToken) => await context.SaveChangesAsync(cancellationToken);

    public Task<ComplianceCase?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Cases.AsSplitQuery().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);

    public async Task<Page<ComplianceCaseSummary>> ListAsync(ListComplianceCasesQuery request,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var ids = readableIds.ToArray();
        var query = context.Cases.AsNoTracking().Where(value => ids.Contains(value.Id));
        if (customerScope is { } scope) query = query.Where(value => value.CustomerId == scope);
        if (request.CustomerId is { } customer && customer != customerScope)
            query = query.Where(value => value.CustomerId == customer);
        if (request.Type is { } type) query = query.Where(value => value.Type == type);
        if (request.Status is { } status) query = query.Where(value => value.Status == status);
        if (request.Jurisdiction is { } jurisdiction)
            query = query.Where(value => value.RegulatoryJurisdiction == jurisdiction);
        if (request.Risk is { } risk) query = query.Where(value => value.RiskClassification == risk);
        if (request.FromUtc is { } from) query = query.Where(value => value.OpenedAtUtc >= from);
        if (request.ToUtc is { } to) query = query.Where(value => value.OpenedAtUtc <= to);
        if (request.DueFromUtc is { } dueFrom) query = query.Where(value => value.DueAtUtc >= dueFrom);
        if (request.DueToUtc is { } dueTo) query = query.Where(value => value.DueAtUtc <= dueTo);
        if (request.ComplianceOfficerId is { } officer)
            query = query.Where(value => value.ComplianceOfficerId == officer);
        if (request.Search is { Length: > 0 } search)
        {
            query = Guid.TryParse(search, out var id)
                ? query.Where(value => value.Id == id)
                : query.Where(value => value.CaseNumber.StartsWith(search));
        }

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var ordered = request.Sort switch
        {
            "caseNumber" => Order(value => value.CaseNumber),
            "type" => Order(value => value.Type),
            "status" => Order(value => value.Status),
            "jurisdiction" => Order(value => value.RegulatoryJurisdiction),
            "risk" => Order(value => value.RiskClassification),
            "dueDate" => Order(value => value.DueAtUtc),
            _ => Order(value => value.OpenedAtUtc)
        };
        var items = await ordered.ThenBy(value => value.Id).Skip(offset).Take(request.PageSize)
            .Select(value => new ComplianceCaseSummary(value.Id, value.CaseNumber, value.CustomerId, value.Type,
                value.Status, value.RegulatoryJurisdiction, value.RiskClassification, value.OpenedAtUtc,
                value.DueAtUtc, value.ComplianceOfficerId))
            .ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);

        IOrderedQueryable<ComplianceCase> Order<TKey>(Expression<Func<ComplianceCase, TKey>> key) =>
            request.Descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }
}
