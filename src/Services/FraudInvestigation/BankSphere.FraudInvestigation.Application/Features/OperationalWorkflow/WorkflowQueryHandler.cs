using BankSphere.SharedKernel;

namespace BankSphere.FraudInvestigation.Application;

public sealed record InvestigationTimelineEntry(Guid Id, string Kind, DateTimeOffset AtUtc, object Detail);

public sealed class WorkflowQueryHandler(IFraudCaseRepository repository)
{
    public async Task<Page<InvestigationTimelineEntry>> Handle(Guid id, int pageNumber, int pageSize, CancellationToken ct)
    {
        Guard.Against(pageNumber is < 1 or > 1000000 || pageSize is < 1 or > 100,
            "fraud.timeline_page", "Page number must be between 1 and 1,000,000 and page size must be between 1 and 100.");
        var item = await repository.FindAsync(Guard.Id(id, "Investigation"), ct)
            ?? throw new BusinessException("fraud.not_found", "Investigation does not exist.", FailureKind.NotFound);
        var entries = item.Assignments.Select(x => new InvestigationTimelineEntry(x.Id, "assignment", x.AssignedAtUtc, x))
            .Concat(item.Notes.Select(x => new InvestigationTimelineEntry(x.Id, "note", x.AtUtc, x)))
            .Concat(item.StatusHistory.Select(x => new InvestigationTimelineEntry(x.Id, "transition", x.AtUtc, x)))
            .Concat(item.Indicators.Select(x => new InvestigationTimelineEntry(x.Id, "indicator", x.DetectedAtUtc, x)))
            .Concat(item.Evidence.Select(x => new InvestigationTimelineEntry(x.Id, "evidence", x.CollectedAtUtc, x)))
            .Concat(item.HumanReviews.Select(x => new InvestigationTimelineEntry(x.Id, "review", x.RequestedAtUtc, x)))
            .Concat(item.Decisions.Select(x => new InvestigationTimelineEntry(x.Id, "decision", x.DecidedAtUtc, x)))
            .Append(new(item.Id, "opened", item.CreatedAtUtc, new { item.ReportedBy }))
            .OrderByDescending(entry => entry.AtUtc).ThenBy(entry => entry.Id).ToArray();
        return new(entries.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToArray(), pageNumber, pageSize, entries.Length);
    }
}
