using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.FraudInvestigation.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.FraudInvestigation.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(FraudInvestigationDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Cases.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        await metrics.Distribution("severity", rows.Select(row => row.Severity), ct);
        await metrics.Distribution("status", rows.Select(row => row.Status), ct);
        await metrics.Count("open", rows.Where(row => row.IsActive), ct);
        await metrics.Count("overdue", rows.Where(row => row.IsActive && row.ReviewDueAtUtc < now), ct);
        await metrics.Count("pendingHumanReviews", rows.Where(row => row.IsActive)
            .SelectMany(row => row.HumanReviews).Where(review => review.DecidedAtUtc == null), ct);
        await metrics.Count("resolved", rows.Where(row => row.Status == InvestigationStatus.Resolved), ct);
        await metrics.Count("closed", rows.Where(row => row.Status == InvestigationStatus.Closed), ct);
        await metrics.Trend("created", rows.Select(row => row.CreatedAtUtc), ct);
        await metrics.Trend("resolved", rows.SelectMany(row => row.StatusHistory)
            .Where(item => item.NewStatus == InvestigationStatus.Resolved).Select(item => item.AtUtc), ct);
        return metrics.Build();
    }
}

