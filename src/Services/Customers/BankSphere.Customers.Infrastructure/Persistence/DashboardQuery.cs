using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Customers.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(CustomersDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Customers.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        await metrics.Distribution("type", rows.Select(row => row.Type), ct);
        await metrics.Distribution("segment", rows.Select(row => row.Segment), ct);
        await metrics.Distribution("status", rows.Select(row => row.Status), ct);
        await metrics.Distribution("kycStatus", rows.Select(row => row.KycStatus), ct);
        await metrics.Trend("onboarded", rows.Select(row => row.CustomerSince), ct);
        return metrics.Build();
    }
}

