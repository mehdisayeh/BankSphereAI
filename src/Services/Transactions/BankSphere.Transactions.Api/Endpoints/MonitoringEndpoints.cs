using System.Data.Common;
using BankSphere.Persistence;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using BankSphere.SharedKernel;
using BankSphere.Transactions.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BankSphere.Transactions.Api.Endpoints;

public sealed record MonitoringCaseReference(Guid CaseId, DateTimeOffset CreatedAtUtc, string? RiskLevel, string? Severity);
public sealed record MonitoringAlertDetails(Guid Id, Guid TransactionId, Guid AccountId, Guid CustomerId,
    DateTimeOffset DetectedAtUtc, string Rule, decimal RiskScore, string ProcessingStatus,
    IReadOnlyList<MonitoringCaseReference> Investigations);

internal static class MonitoringEndpoints
{
    private const string Reviewer = "fraud-reviewer";

    public static void MapMonitoring(this RouteGroupBuilder group)
    {
        group.MapGet("/monitoring/alerts", async ([AsParameters] AlertParameters request,
            TransactionsDbContext db, HttpContext http, IConfiguration config, CancellationToken ct) =>
        {
            new PageRequest(request.PageNumber, request.PageSize).Validate();
            Guard.Against(request.Search?.Length > 100 || request.Sort is not ("date" or "riskScore" or "rule")
                || request.FromUtc >= request.ToUtc || request.TransactionId == Guid.Empty
                || request.AccountId == Guid.Empty || request.CustomerId == Guid.Empty
                || request.MinRiskScore is < 0 or > 100 || request.MaxRiskScore is < 0 or > 100
                || request.MinRiskScore > request.MaxRiskScore, "monitoring.invalid_filter", "Invalid alert filters.");
            if (request.FromUtc is { } from) Guard.Utc(from);
            if (request.ToUtc is { } to) Guard.Utc(to);
            if (!Configured(config)) return Unavailable();

            return await ReadAsync(async () =>
            {
                var query = Scope(db, http);
                if (request.TransactionId is { } transactionId) query = query.Where(row => row.TransactionId == transactionId);
                if (request.AccountId is { } accountId) query = query.Where(row => row.AccountId == accountId);
                if (request.CustomerId is { } customerId) query = query.Where(row => row.CustomerId == customerId);
                if (request.MinRiskScore is { } min) query = query.Where(row => row.RiskScore >= min);
                if (request.MaxRiskScore is { } max) query = query.Where(row => row.RiskScore <= max);
                if (request.FromUtc is { } start) query = query.Where(row => row.DetectedAtUtc >= start);
                if (request.ToUtc is { } end) query = query.Where(row => row.DetectedAtUtc < end);
                if (request.Search?.Trim() is { Length: > 0 } search)
                    query = Guid.TryParse(search, out var id)
                        ? query.Where(row => row.Id == id || row.TransactionId == id)
                        : query.Where(row => row.Rule.StartsWith(search));
                var ordered = request.Sort switch
                {
                    "rule" => request.Descending ? query.OrderByDescending(row => row.Rule) : query.OrderBy(row => row.Rule),
                    "riskScore" => request.Descending ? query.OrderByDescending(row => row.RiskScore) : query.OrderBy(row => row.RiskScore),
                    _ => request.Descending ? query.OrderByDescending(row => row.DetectedAtUtc) : query.OrderBy(row => row.DetectedAtUtc)
                };
                var total = await query.CountAsync(ct);
                var alerts = await ordered.ThenBy(row => row.Id).Skip((request.PageNumber - 1) * request.PageSize)
                    .Take(request.PageSize).ToListAsync(ct);
                return Results.Ok(new Page<MonitoringAlertDetails>(await Details(db, http, alerts, ct),
                    request.PageNumber, request.PageSize, total));
            });
        }).RequireAuthorization("banking-reader", Reviewer).RequiresScopedBankingCollection(BankingResource.Transactions)
            .Produces<Page<MonitoringAlertDetails>>();

        group.MapGet("/monitoring/alerts/{id:guid}", async (Guid id, TransactionsDbContext db,
            HttpContext http, IConfiguration config, CancellationToken ct) =>
        {
            if (!Configured(config)) return Unavailable();
            return await ReadAsync(async () =>
            {
                var alert = await Scope(db, http).SingleOrDefaultAsync(row => row.Id == id, ct);
                return alert is null ? Results.NotFound() : Results.Ok((await Details(db, http, [alert], ct))[0]);
            });
        }).RequireAuthorization("banking-reader", Reviewer).RequiresScopedBankingCollection(BankingResource.Transactions)
            .Produces<MonitoringAlertDetails>();

        group.MapDashboardSection<TransactionsDbContext>("monitoring", Reviewer, BankingResource.Transactions,
            async (db, http, window, now, ct) =>
            {
                if (!Configured(http.RequestServices.GetRequiredService<IConfiguration>()))
                    throw new MonitoringSourceUnavailableException();
                var health = await http.RequestServices.GetRequiredService<HealthCheckService>()
                    .CheckHealthAsync(check => check.Name == "rabbitmq", ct);
                var alerts = Scope(db, http);
                var latest = await alerts.MaxAsync(row => (DateTimeOffset?)row.DetectedAtUtc, ct);
                var unavailable = health.Status != HealthStatus.Healthy;
                var selected = alerts.Where(row => row.DetectedAtUtc >= window.FromUtc && row.DetectedAtUtc < window.ToUtc);
                if (unavailable && !await selected.AnyAsync(ct))
                    throw new MonitoringSourceUnavailableException();
                var metrics = new DashboardMetrics(window, now);
                await metrics.Count("suspiciousTransactions", selected.Select(row => row.TransactionId).Distinct(), ct, period: true);
                await metrics.Distribution("detectionRule", selected.Select(row => row.Rule), ct, period: true);
                await metrics.Trend("detections", selected.Select(row => row.DetectedAtUtc), ct, includeEmpty: !unavailable);
                return metrics.Build() with
                {
                    Coverage = new(unavailable ? "sourceUnavailable" : "observedEvents", latest)
                };
            }).RequireAuthorization("banking-reader");
    }

    private static bool Configured(IConfiguration config) => config.GetConnectionString("rabbitmq") is { Length: > 0 };

    private static IResult Unavailable() => Results.Problem(statusCode: 503, title: "monitoring.source_unavailable");

    private static async Task<IResult> ReadAsync(Func<Task<IResult>> run)
    {
        try { return await run(); }
        catch (Exception exception) when (exception is DbException or TimeoutException) { return Unavailable(); }
    }

    private static IQueryable<MonitoringAlert> Scope(TransactionsDbContext db, HttpContext http)
    {
        var transactionIds = http.BankingCollectionReadIds(BankingResource.Transactions).ToArray();
        var accountIds = http.BankingReadGrantIds(BankingResource.Accounts).ToArray();
        var customerIds = http.BankingReadGrantIds(BankingResource.Customers).ToArray();
        return db.Alerts.AsNoTracking().Where(row => transactionIds.Contains(row.TransactionId)
            && accountIds.Contains(row.AccountId) && customerIds.Contains(row.CustomerId));
    }

    private static async Task<MonitoringAlertDetails[]> Details(TransactionsDbContext db, HttpContext http,
        IReadOnlyList<MonitoringAlert> alerts, CancellationToken ct)
    {
        var caseIds = http.BankingReadGrantIds(BankingResource.FraudCases).ToArray();
        var ids = alerts.Select(row => row.Id).ToArray();
        var links = await db.MonitoringCases.AsNoTracking()
            .Where(row => ids.Contains(row.AlertId) && caseIds.Contains(row.CaseId))
            .OrderBy(row => row.CreatedAtUtc).ThenBy(row => row.CaseId).ToListAsync(ct);
        var byAlert = links.ToLookup(row => (row.AlertId, row.TransactionId));
        return alerts.Select(alert =>
        {
            var investigations = byAlert[(alert.Id, alert.TransactionId)]
                .Select(row => new MonitoringCaseReference(row.CaseId, row.CreatedAtUtc, row.RiskLevel, row.Severity)).ToArray();
            return new MonitoringAlertDetails(alert.Id, alert.TransactionId, alert.AccountId, alert.CustomerId,
                alert.DetectedAtUtc, alert.Rule, alert.RiskScore,
                investigations.Length == 0 ? "Detected" : "InvestigationCreated", investigations);
        }).ToArray();
    }

    public sealed record AlertParameters(string? Search = null, [property: Microsoft.AspNetCore.Mvc.FromQuery] Guid? TransactionId = null,
        [property: Microsoft.AspNetCore.Mvc.FromQuery] Guid? AccountId = null,
        [property: Microsoft.AspNetCore.Mvc.FromQuery] Guid? CustomerId = null,
        decimal? MinRiskScore = null, decimal? MaxRiskScore = null,
        DateTimeOffset? FromUtc = null, DateTimeOffset? ToUtc = null, int PageNumber = 1, int PageSize = 25,
        string Sort = "date", bool Descending = true);

    private sealed class MonitoringSourceUnavailableException : TimeoutException;
}
