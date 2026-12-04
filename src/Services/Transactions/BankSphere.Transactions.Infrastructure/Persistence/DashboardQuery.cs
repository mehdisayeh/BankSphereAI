using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(TransactionsDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Transactions.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        var selected = rows.Where(row => row.TransactionDateUtc >= window.FromUtc && row.TransactionDateUtc < window.ToUtc);
        await metrics.Count("total", selected, ct, period: true);
        await metrics.Count("incoming", selected.Where(row => row.Direction == TransactionDirection.Credit), ct, period: true);
        await metrics.Count("outgoing", selected.Where(row => row.Direction == TransactionDirection.Debit), ct, period: true);
        await metrics.Distribution("direction", selected.Select(row => row.Direction), ct, period: true);
        await metrics.Distribution("type", selected.Select(row => row.Type), ct, period: true);
        await metrics.Distribution("status", selected.Select(row => row.Status), ct, period: true);
        var amounts = await selected.GroupBy(row => row.Amount.Currency)
            .Select(group => new DashboardAmount(group.Key, group.Sum(row => row.Amount.Amount))).ToListAsync(ct);
        metrics.Amounts("amountByCurrency", amounts, period: true);
        await metrics.Trend("activity", selected.Select(row => row.TransactionDateUtc), ct);
        var anchor = new DateTimeOffset(window.FromUtc.UtcDateTime.Date, TimeSpan.Zero);
        var dailyAmounts = await selected.GroupBy(row => new
            {
                Day = EF.Functions.DateDiffDay(anchor, row.TransactionDateUtc),
                row.Amount.Currency,
                row.Direction
            }).Select(group => new { group.Key.Day, group.Key.Currency, group.Key.Direction,
                Amount = group.Sum(row => row.Amount.Amount) }).ToListAsync(ct);
        metrics.AmountTrend("volumeByCurrency", dailyAmounts.Select(row => new DashboardDailyAmount(row.Day, row.Currency, row.Amount)));
        metrics.AmountTrend("incomingVolumeByCurrency", dailyAmounts.Where(row => row.Direction == TransactionDirection.Credit)
            .Select(row => new DashboardDailyAmount(row.Day, row.Currency, row.Amount)));
        metrics.AmountTrend("outgoingVolumeByCurrency", dailyAmounts.Where(row => row.Direction == TransactionDirection.Debit)
            .Select(row => new DashboardDailyAmount(row.Day, row.Currency, row.Amount)));
        var recent = await selected.OrderByDescending(row => row.TransactionDateUtc).ThenBy(row => row.Id).Take(10)
            .Select(row => new { row.Id, row.TransactionDateUtc, row.Type, row.Direction,
                row.Status, row.Amount.Amount, row.Amount.Currency }).ToListAsync(ct);
        return metrics.Build(recent.Select(row => new DashboardRecentTransaction(row.Id, row.TransactionDateUtc,
            row.Type.ToString(), row.Direction.ToString(), row.Status.ToString(), row.Amount, row.Currency.Code)).ToArray());
    }
}
