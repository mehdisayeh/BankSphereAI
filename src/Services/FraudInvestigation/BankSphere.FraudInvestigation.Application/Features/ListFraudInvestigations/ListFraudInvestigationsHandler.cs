using BankSphere.SharedKernel;

namespace BankSphere.FraudInvestigation.Application;

public sealed class ListFraudInvestigationsHandler(IFraudCaseRepository repository)
{
    public Task<Page<FraudInvestigationSummary>> Handle(ListFraudInvestigationsQuery query,
        IReadOnlyCollection<Guid> readableIds, Guid? transactionScope, CancellationToken cancellationToken)
    {
        new PageRequest(query.PageNumber, query.PageSize).Validate();
        Guard.Against(query.Sort is not ("date" or "caseNumber" or "status" or "severity" or "priority" or "riskScore" or "reviewDueAtUtc"),
            "pagination.sort", "Sort must be date, caseNumber, status, severity, priority, riskScore or reviewDueAtUtc.");
        if (query.CustomerId is { } customer) Guard.Id(customer, "Customer");
        if (query.AccountId is { } account) Guard.Id(account, "Account");
        if (query.TransactionId is { } transaction) Guard.Id(transaction, "Transaction");
        if (query.Status is { } status) Guard.Defined(status);
        if (query.Severity is { } severity) Guard.Defined(severity);
        Guard.Against(query.Priority is < 1 or > 5, "fraud.priority_filter", "Priority must be 1..5.");
        if (query.FromUtc is { } from) Guard.Utc(from);
        if (query.ToUtc is { } to) Guard.Utc(to);
        Guard.Against(query.FromUtc > query.ToUtc, "fraud.date_filter", "From must precede to.");
        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 100, "fraud.search", "Search must be at most 100 characters.");

        return repository.ListAsync(query with
        {
            Search = search,
            CaseType = Filter(query.CaseType, "Case type"),
            DetectionSource = Filter(query.DetectionSource, "Detection source"),
            RiskLevel = Filter(query.RiskLevel, "Risk level"),
            AssignedInvestigatorId = Filter(query.AssignedInvestigatorId, "Investigator"),
            ReviewerId = Filter(query.ReviewerId, "Reviewer")
        }, readableIds, transactionScope, cancellationToken);
    }

    private static string? Filter(string? value, string name) => value is null ? null : Guard.Text(value.Trim(), name);
}
