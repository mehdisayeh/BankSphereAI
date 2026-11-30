using System.Linq.Expressions;
using BankSphere.FraudInvestigation.Application;
using BankSphere.FraudInvestigation.Domain;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.FraudInvestigation.Infrastructure;

public sealed class FraudCaseRepository(FraudInvestigationDbContext context) : IFraudCaseRepository
{
    public async Task AddAsync(FraudCase fraudCase, CancellationToken cancellationToken)
    {
        context.Cases.Add(fraudCase);
        await context.SaveChangesAsync(cancellationToken);
    }
    public Task<FraudCase?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Cases.AsSplitQuery().SingleOrDefaultAsync(value => value.Id == id, cancellationToken);
    public async Task SaveAsync(CancellationToken cancellationToken) => await context.SaveChangesAsync(cancellationToken);
    public Task<bool> HasActiveAsync(Guid transaction, string category, CancellationToken cancellationToken) =>
        context.Cases.AnyAsync(value => value.TransactionId == transaction && value.Category == category && value.IsActive, cancellationToken);

    public async Task<Page<FraudInvestigationSummary>> ListAsync(ListFraudInvestigationsQuery request,
        IReadOnlyCollection<Guid> readableIds, Guid? transactionScope, CancellationToken cancellationToken)
    {
        if (readableIds.Count == 0)
            return new([], request.PageNumber, request.PageSize, 0);

        var ids = readableIds.ToArray();
        var query = context.Cases.AsNoTracking().Where(value => ids.Contains(value.Id));
        if (transactionScope is { } scope) query = ForTransaction(query, scope);
        if (request.TransactionId is { } transaction && transaction != transactionScope) query = ForTransaction(query, transaction);
        if (request.CustomerId is { } customer) query = query.Where(value => value.CustomerId == customer);
        if (request.AccountId is { } account) query = query.Where(value => value.AccountId == account);
        if (request.Status is { } status) query = query.Where(value => value.Status == status);
        if (request.Severity is { } severity) query = query.Where(value => value.Severity == severity);
        if (request.Priority is { } priority) query = query.Where(value => value.Priority == priority);
        if (request.CaseType is { } type) query = query.Where(value => value.CaseType == type);
        if (request.DetectionSource is { } source) query = query.Where(value => value.DetectionSource == source);
        if (request.RiskLevel is { } risk) query = query.Where(value => value.RiskLevel == risk);
        if (request.FromUtc is { } from) query = query.Where(value => value.CreatedAtUtc >= from);
        if (request.ToUtc is { } to) query = query.Where(value => value.CreatedAtUtc <= to);
        if (request.AssignedInvestigatorId is { } investigator)
            query = query.Where(value => value.AssignedInvestigatorId == investigator);
        if (request.ReviewerId is { } reviewer)
            query = query.Where(value => value.Status == InvestigationStatus.AwaitingHumanReview
                && value.HumanReviews.Any(review => review.DecidedAtUtc == null && review.Reviewer == reviewer));
        if (request.Search is { Length: > 0 } search)
        {
            query = Guid.TryParse(search, out var id)
                ? query.Where(value => value.Id == id || value.TransactionId == id
                    || value.TransactionLinks.Any(link => link.TransactionId == id))
                : query.Where(value => value.CaseNumber.StartsWith(search));
        }

        var total = await query.CountAsync(cancellationToken);
        var offset = (request.PageNumber - 1) * request.PageSize;
        if (offset >= total)
            return new([], request.PageNumber, request.PageSize, total);

        var ordered = request.Sort switch
        {
            "caseNumber" => Order(value => value.CaseNumber),
            "status" => Order(value => value.Status),
            "severity" => Order(value => value.Severity),
            "priority" => Order(value => value.Priority),
            "riskScore" => Order(value => value.RiskScore),
            "reviewDueAtUtc" => Order(value => value.ReviewDueAtUtc),
            _ => Order(value => value.CreatedAtUtc)
        };
        var items = await ordered.ThenBy(value => value.Id).Skip(offset).Take(request.PageSize)
            .Select(value => new FraudInvestigationSummary(value.Id, value.CaseNumber, value.CustomerId,
                value.AccountId, value.TransactionId, value.Status, value.Severity, value.Priority, value.CaseType,
                value.RiskScore, value.RiskLevel, value.DetectionSource, value.CreatedAtUtc, value.ReviewDueAtUtc,
                value.AssignedInvestigatorId, value.AssignedTeamId,
                value.Status == InvestigationStatus.AwaitingHumanReview
                    ? value.HumanReviews.Where(review => review.DecidedAtUtc == null)
                        .OrderByDescending(review => review.RequestedAtUtc).ThenBy(review => review.Id)
                        .Select(review => review.Reviewer).FirstOrDefault()
                    : null))
            .ToListAsync(cancellationToken);
        return new(items, request.PageNumber, request.PageSize, total);

        IOrderedQueryable<FraudCase> Order<TKey>(Expression<Func<FraudCase, TKey>> key) =>
            request.Descending ? query.OrderByDescending(key) : query.OrderBy(key);
    }

    private static IQueryable<FraudCase> ForTransaction(IQueryable<FraudCase> query, Guid transactionId) =>
        query.Where(value => value.TransactionId == transactionId
            || value.TransactionLinks.Any(link => link.TransactionId == transactionId));
}
