using BankSphere.SharedKernel;

namespace BankSphere.Compliance.Application;

public sealed class ListComplianceCasesHandler(IComplianceRepository repository)
{
    public Task<Page<ComplianceCaseSummary>> Handle(ListComplianceCasesQuery query,
        IReadOnlyCollection<Guid> readableIds, Guid? customerScope, CancellationToken cancellationToken)
    {
        new PageRequest(query.PageNumber, query.PageSize).Validate();
        Guard.Against(query.Sort is not ("date" or "caseNumber" or "type" or "status" or "jurisdiction" or "risk" or "dueDate"),
            "pagination.sort", "Sort must be date, caseNumber, type, status, jurisdiction, risk or dueDate.");
        if (query.CustomerId is { } customer) Guard.Id(customer, "Customer");
        if (query.Type is { } type) Guard.Defined(type);
        if (query.Status is { } status) Guard.Defined(status);
        if (query.Risk is { } risk) Guard.Defined(risk);
        ValidateRange(query.FromUtc, query.ToUtc, "Opening date");
        ValidateRange(query.DueFromUtc, query.DueToUtc, "Due date");

        var search = query.Search?.Trim();
        Guard.Against(search?.Length > 100, "compliance.search", "Search must be at most 100 characters.");
        return repository.ListAsync(query with
        {
            Search = search,
            Jurisdiction = query.Jurisdiction is null ? null : Guard.Country(query.Jurisdiction.Trim()),
            ComplianceOfficerId = query.ComplianceOfficerId is null ? null : Guard.Text(query.ComplianceOfficerId.Trim(), "Compliance officer")
        }, readableIds, customerScope, cancellationToken);
    }

    private static void ValidateRange(DateTimeOffset? from, DateTimeOffset? to, string name)
    {
        if (from is { } start) Guard.Utc(start);
        if (to is { } end) Guard.Utc(end);
        Guard.Against(from > to, "compliance.date_filter", $"{name} start must precede or equal end.");
    }
}
