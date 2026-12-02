using System.Globalization;

namespace BankSphere.SharedKernel;

public sealed record DashboardValue(string Label, decimal Value, string Unit = "count", string? Currency = null,
    DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null);

public sealed record DashboardSection(DateTimeOffset ReadAtUtc, DashboardWindow Window,
    IReadOnlyDictionary<string, IReadOnlyList<DashboardValue>> Snapshot,
    IReadOnlyDictionary<string, IReadOnlyList<DashboardValue>> Period,
    IReadOnlyList<DashboardRecentTransaction>? Recent = null, DashboardCoverage? Coverage = null);

public sealed record DashboardRecentTransaction(Guid Id, DateTimeOffset TransactionDateUtc, string Type,
    string Direction, string Status, decimal Amount, string Currency);

public sealed record DashboardCoverage(string Status, DateTimeOffset? LatestObservedAtUtc);

public sealed record DashboardWindow(DateTimeOffset FromUtc, DateTimeOffset ToUtc, string Interval, string TimeZone = "UTC")
{


    public static DashboardWindow? Parse(DateTimeOffset? from, DateTimeOffset? to, string? interval, DateTimeOffset now)
    {
        var end = to ?? now;
        if (end < DateTimeOffset.UnixEpoch || end > now) return null;
        var start = from ?? end.AddDays(-30);
        interval ??= "day";
        return start.Offset == TimeSpan.Zero && end.Offset == TimeSpan.Zero && start < end
            && start >= DateTimeOffset.UnixEpoch && end - start <= TimeSpan.FromDays(366)
            && interval is "day" or "week" or "month" ? new(start, end, interval) : null;
    }

    public DashboardValue[] CountTrend(IReadOnlyDictionary<int, long> days, bool includeEmpty = true) =>
        Buckets().Select(bucket => new DashboardValue(bucket.Label,
            days.Where(day => day.Key >= bucket.FirstDay && day.Key < bucket.EndDay).Sum(day => day.Value),
            FromUtc: bucket.FromUtc, ToUtc: bucket.ToUtc)).Where(point => includeEmpty || point.Value > 0).ToArray();

    public IEnumerable<Bucket> Buckets()
    {
        var anchor = new DateTimeOffset(FromUtc.UtcDateTime.Date, TimeSpan.Zero);
        var boundary = Interval switch
        {
            "month" => anchor.AddDays(1 - anchor.Day),
            "week" => anchor.AddDays(-((int)anchor.DayOfWeek + 6) % 7),
            _ => anchor
        };
        while (boundary < ToUtc)
        {
            var next = Interval switch
            {
                "month" => boundary.AddMonths(1),
                "week" => boundary.AddDays(7),
                _ => boundary.AddDays(1)
            };
            var start = boundary < FromUtc ? FromUtc : boundary;
            var end = next > ToUtc ? ToUtc : next;
            var firstDay = (start.UtcDateTime.Date - anchor.UtcDateTime).Days;
            var endDay = (end.UtcDateTime.Date - anchor.UtcDateTime).Days + (end.TimeOfDay == TimeSpan.Zero ? 0 : 1);
            yield return new(boundary.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), start, end, firstDay, endDay);
            boundary = next;
        }
    }

    public sealed record Bucket(string Label, DateTimeOffset FromUtc, DateTimeOffset ToUtc, int FirstDay, int EndDay);
}
