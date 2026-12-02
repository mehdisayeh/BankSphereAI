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
            .Select(group => new { Day = group.Key, Count = group.Count() }).ToDictionaryAsync(row => row.Day, row => row.Count, ct);
        Period[name] = Buckets().Select(bucket => new DashboardValue(bucket.Label,
            days.Where(day => day.Key >= bucket.FirstDay && day.Key < bucket.EndDay).Sum(day => day.Value),
            FromUtc: bucket.FromUtc, ToUtc: bucket.ToUtc)).Where(point => includeEmpty || point.Value > 0).ToArray();
    }

    public void AmountTrend(string name, IEnumerable<DashboardDailyAmount> amounts)
    {
        var currencies = amounts.GroupBy(row => row.Currency.Code).OrderBy(group => group.Key, StringComparer.Ordinal);
        var buckets = Buckets().ToArray();
        Period[name] = currencies.SelectMany(currency => buckets.Select(bucket => new DashboardValue(bucket.Label,
            currency.Where(day => day.Day >= bucket.FirstDay && day.Day < bucket.EndDay).Sum(day => day.Amount),
            "currency", currency.Key, bucket.FromUtc, bucket.ToUtc))).ToArray();
    }

    private IEnumerable<Bucket> Buckets()
    {
        var anchor = new DateTimeOffset(window.FromUtc.UtcDateTime.Date, TimeSpan.Zero);
        var boundary = window.Interval switch
        {
            "month" => anchor.AddDays(1 - anchor.Day),
            "week" => anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7),
            _ => anchor
        };
        while (boundary < window.ToUtc)
        {
            var next = window.Interval switch
            {
                "month" => boundary.AddMonths(1),
                "week" => boundary.AddDays(7),
                _ => boundary.AddDays(1)
            };
            var start = boundary < window.FromUtc ? window.FromUtc : boundary;
            var end = next > window.ToUtc ? window.ToUtc : next;
            var firstDay = (start.UtcDateTime.Date - anchor.UtcDateTime).Days;
            var endDay = (end.UtcDateTime.Date - anchor.UtcDateTime).Days + (end.TimeOfDay == TimeSpan.Zero ? 0 : 1);
            yield return new(boundary.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start, end, firstDay, endDay);
            boundary = next;
        }
    }

    private sealed record Bucket(string Label, DateTimeOffset FromUtc, DateTimeOffset ToUtc, int FirstDay, int EndDay);
}

public sealed record DashboardAmount(Currency Currency, decimal Amount);
public sealed record DashboardDailyAmount(int Day, Currency Currency, decimal Amount);
