using BankSphere.CreditAssessment.Domain;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.CreditAssessment.Infrastructure;

public static class DevelopmentSeed
{
    public const int Count = 5;

    public static Task LoadAsync(CreditAssessmentDbContext database, CancellationToken cancellationToken) =>
        database.SeedBatchAsync(async token =>
        {
            var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.CreditApplicationId, Count);
            var existing = await database.Applications.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToArrayAsync(token);
            var currency = new Currency("EUR");
            for (var index = 0; index < ids.Length; index++)
            {
                if (existing.Contains(ids[index])) continue;
                database.Applications.Add(CreditApplication.CreateDraftApplication(SyntheticDataset.CustomerId(index),
                    "DEMO-CREDIT", "Synthetic development fixture", new(2500, currency), 12, SyntheticDataset.Source,
                    new("Salaried", new(3000, currency), new(1000, currency), new(0, currency), new(700, currency)),
                    SyntheticDataset.Epoch, ids[index]));
            }
        }, cancellationToken);
}
