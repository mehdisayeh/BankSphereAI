using System.Globalization;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Persistence;

public sealed class DashboardMetrics(DashboardWindow window, DateTimeOffset now)
{
    public Dictionary<string, IReadOnlyList<DashboardValue>> Snapshot { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, IReadOnlyList<DashboardValue>> Period { get; } = new(StringComparer.Ordinal);

    public DashboardSection Build(IReadOnlyList<DashboardRecentTransaction>? recent = null) => new(now, window, Snapshot, Period, recent);

    public async Task Count<T>(string name, IQueryable<T> source, CancellationToken ct, bool period = false) =>
        (period ? Period : Snapshot)[name] = [new(name, await source.CountAsync(ct))];

    public async Task Distribution<TKey>(string name, IQueryable<TKey> source, CancellationToken ct, bool period = false,
        Func<TKey, string>? label = null)
    {
        var groups = await source.GroupBy(key => key).Select(group => new { group.Key, Value = group.Count() }).ToListAsync(ct);
        (period ? Period : Snapshot)[name] = groups.Select(group => new DashboardValue(
            label?.Invoke(group.Key) ?? Convert.ToString(group.Key, CultureInfo.InvariantCulture) ?? "", group.Value))
            .OrderBy(value => value.Label, StringComparer.Ordinal).ToArray();
    }

    public void Amounts(string name, IEnumerable<DashboardAmount> groups, bool period = false) =>
        (period ? Period : Snapshot)[name] = groups.Select(group =>
            new DashboardValue(group.Currency.Code, group.Amount, "currency", group.Currency.Code))
            .OrderBy(value => value.Label, StringComparer.Ordinal).ToArray();

    public async Task Trend(string name, IQueryable<DateTimeOffset> dates, CancellationToken ct, bool includeEmpty = true)
    {
        var anchor = new DateTimeOffset(window.FromUtc.UtcDateTime.Date, TimeSpan.Zero);
        var days = await dates.Where(date => date >= window.FromUtc && date < window.ToUtc)
            .GroupBy(date => EF.Functions.DateDiffDay(anchor, date))
            .Select(group => new { Day = group.Key, Count = group.LongCount() }).ToDictionaryAsync(row => row.Day, row => row.Count, ct);
        Period[name] = window.CountTrend(days, includeEmpty);
    }

    public void AmountTrend(string name, IEnumerable<DashboardDailyAmount> amounts)
    {
        var currencies = amounts.GroupBy(row => row.Currency.Code).OrderBy(group => group.Key, StringComparer.Ordinal);
        var buckets = window.Buckets().ToArray();
        Period[name] = currencies.SelectMany(currency => buckets.Select(bucket => new DashboardValue(bucket.Label,
            currency.Where(day => day.Day >= bucket.FirstDay && day.Day < bucket.EndDay).Sum(day => day.Amount),
            "currency", currency.Key, bucket.FromUtc, bucket.ToUtc))).ToArray();
    }

}

public sealed record DashboardAmount(Currency Currency, decimal Amount);
public sealed record DashboardDailyAmount(int Day, Currency Currency, decimal Amount);
