using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.Accounts.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Accounts.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(AccountsDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Accounts.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        await metrics.Distribution("type", rows.Select(row => row.Type), ct);
        await metrics.Distribution("currency", rows.Select(row => row.Currency), ct, label: currency => currency.Code);
        await metrics.Distribution("status", rows.Select(row => row.Status), ct);
        await metrics.Count("frozen", rows.Where(row => row.Status == AccountStatus.Frozen), ct);
        await metrics.Count("suspended", rows.Where(row => row.Status == AccountStatus.Suspended), ct);
        await metrics.Count("restricted", rows.Where(row => row.Restrictions.Any(item => item.EffectiveAtUtc <= now
            && item.RemovedAtUtc == null && (item.ExpiresAtUtc == null || item.ExpiresAtUtc > now))), ct);
        await metrics.Trend("opened", rows.Select(row => row.OpeningDateUtc), ct);
        return metrics.Build();
    }
}

