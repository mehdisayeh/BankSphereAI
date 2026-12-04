using BankSphere.Compliance.Domain;
using BankSphere.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Compliance.Infrastructure;

public static class DevelopmentSeed
{
    public const int Count = 10;

    public static Task LoadAsync(ComplianceDbContext database, CancellationToken cancellationToken) =>
        database.SeedBatchAsync(async token =>
        {
            var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.ComplianceCaseId, Count);
            var existing = await database.Cases.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToArrayAsync(token);
            for (var index = 0; index < ids.Length; index++)
            {
                if (existing.Contains(ids[index])) continue;
                var review = ComplianceCase.Open(SyntheticDataset.CustomerId(index), ComplianceCaseType.PeriodicKyc,
                    "FR", "Synthetic development fixture", SyntheticDataset.Source, SyntheticDataset.Epoch.AddDays(30),
                    SyntheticDataset.Epoch, ids[index]);
                if (index >= 5)
                {
                    var now = SyntheticDataset.Epoch.AddDays(index);
                    review.BeginReview("synthetic-compliance-officer", now);
                    review.AssessRisk(index >= 8 ? RiskClassification.High : RiskClassification.Medium,
                        "Demo due diligence", "Synthetic risk assessment", "synthetic-compliance-officer", now);
                    if (index >= 7) review.RequestEvidence("synthetic-compliance-officer", "Updated identification required", now);
                }
                database.Cases.Add(review);
            }
        }, cancellationToken);
}
