using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.CreditAssessment.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.CreditAssessment.Infrastructure;

public static class DashboardQuery
{
    public static async Task<DashboardSection> ReadAsync(CreditAssessmentDbContext database, Guid[] ids,
        DashboardWindow window, DateTimeOffset now, CancellationToken ct)
    {
        var rows = database.Applications.AsNoTracking().Where(row => ids.Contains(row.Id));
        var metrics = new DashboardMetrics(window, now);
        await metrics.Count("total", rows, ct);
        await metrics.Distribution("status", rows.Select(row => row.Status), ct);
        await metrics.Distribution("product", rows.Select(row => row.LoanProductId), ct);
        await metrics.Count("pendingReviews", rows.Where(row => row.Status == CreditApplicationStatus.AwaitingHumanReview), ct);
        var decisions = rows.SelectMany(row => row.DecisionHistory)
            .Where(item => item.Status == CreditApplicationStatus.Approved || item.Status == CreditApplicationStatus.Rejected);
        await metrics.Distribution("humanDecision", decisions.Select(item => item.Status), ct);
        var amounts = await rows.GroupBy(row => row.RequestedAmount.Currency)
            .Select(group => new DashboardAmount(group.Key, group.Sum(row => row.RequestedAmount.Amount))).ToListAsync(ct);
        metrics.Amounts("requestedByCurrency", amounts);
        await metrics.Trend("created", rows.Select(row => row.CreatedAtUtc), ct);
        await metrics.Trend("latestSubmission", rows.Where(row => row.SubmittedAtUtc.HasValue).Select(row => row.SubmittedAtUtc!.Value), ct);
        await metrics.Trend("decisions", decisions.Select(item => item.AtUtc), ct);
        return metrics.Build();
    }
}

