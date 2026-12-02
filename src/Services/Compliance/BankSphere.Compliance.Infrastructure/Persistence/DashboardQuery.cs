using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.Compliance.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Compliance.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(ComplianceDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Cases.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        await metrics.Distribution("status", rows.Select(row => row.Status), ct);
        await metrics.Distribution("type", rows.Select(row => row.Type), ct);
        await metrics.Distribution("risk", rows.Select(row => row.RiskClassification), ct);
        await metrics.Distribution("decision", rows.Where(row => row.Decision != null).Select(row => row.Decision), ct);
        var pending = rows.Where(row => row.Status == ComplianceStatus.Open || row.Status == ComplianceStatus.UnderReview
            || row.Status == ComplianceStatus.AwaitingEvidence);
        await metrics.Count("pendingReviews", pending, ct);
        await metrics.Count("overdue", pending.Where(row => row.DueAtUtc < now), ct);
        await metrics.Count("completed", rows.Where(row => row.Status == ComplianceStatus.Approved
            || row.Status == ComplianceStatus.Rejected || row.Status == ComplianceStatus.Closed), ct);
        await metrics.Trend("opened", rows.Select(row => row.OpenedAtUtc), ct);
        await metrics.Trend("reviewStarted", rows.SelectMany(row => row.ReviewHistory)
            .Where(item => item.NewStatus == ComplianceStatus.UnderReview).Select(item => item.AtUtc), ct);
        await metrics.Trend("decisions", rows.Where(row => row.ReviewedAtUtc.HasValue).Select(row => row.ReviewedAtUtc!.Value), ct);
        return metrics.Build();
    }
}

