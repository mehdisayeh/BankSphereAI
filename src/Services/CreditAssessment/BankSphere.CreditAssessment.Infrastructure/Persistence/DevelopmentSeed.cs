using BankSphere.CreditAssessment.Domain;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.CreditAssessment.Infrastructure;

public static class DevelopmentSeed
{
    public const int Count = 10;

    public static Task LoadAsync(CreditAssessmentDbContext database, CancellationToken cancellationToken) =>
        database.SeedBatchAsync(async token =>
        {
            var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.CreditApplicationId, Count);
            var existing = await database.Applications.Where(item => ids.Contains(item.Id)).Select(item => item.Id).ToArrayAsync(token);
            var currency = new Currency("EUR");
            for (var index = 0; index < ids.Length; index++)
            {
                if (existing.Contains(ids[index])) continue;
                var application = CreditApplication.CreateDraftApplication(SyntheticDataset.CustomerId(index),
                    "DEMO-CREDIT", "Synthetic development fixture", new(2500, currency), 12, SyntheticDataset.Source,
                    new("Salaried", new(3000, currency), new(1000, currency), new(0, currency), new(700, currency)),
                    SyntheticDataset.Epoch, ids[index]);
                if (index >= 5)
                {
                    var now = SyntheticDataset.Epoch.AddDays(index);
                    application.AddIncomeSource("Salary", new(3000, currency), $"demo-income:{index}", now);
                    application.AttachDocument("Income statement", $"demo-document:{index}", now);
                    application.SubmitApplication(now, SyntheticDataset.Source);
                    if (index >= 7) application.BeginAssessment("synthetic-officer", now);
                    if (index == 9) application.RequestAdditionalDocuments("synthetic-officer", "Additional income verification", now);
                    application.ClearDomainEvents();
                }
                database.Applications.Add(application);
            }
        }, cancellationToken);
}
