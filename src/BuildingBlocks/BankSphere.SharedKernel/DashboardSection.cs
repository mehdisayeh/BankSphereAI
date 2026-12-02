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
}


