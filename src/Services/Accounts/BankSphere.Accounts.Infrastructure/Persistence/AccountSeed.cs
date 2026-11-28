using BankSphere.Accounts.Domain;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Accounts.Infrastructure;

public static class AccountSeed
{
    public static Task LoadAsync(AccountsDbContext database, CancellationToken cancellationToken) =>
        database.SeedBatchAsync(token => StageAsync(database, token), cancellationToken);

    private static async Task StageAsync(AccountsDbContext database, CancellationToken cancellationToken)
    {
        var ids = Enumerable.Range(0, SyntheticDataset.AccountCount).Select(SyntheticDataset.AccountId).ToArray();
        var existing = (await database.Accounts.Where(row => ids.Contains(row.Id)).Select(row => row.Id)
            .ToListAsync(cancellationToken)).ToHashSet();
        var currency = new Currency("EUR");
        var now = SyntheticDataset.Epoch.AddMonths(1);
        for (var index = 0; index < ids.Length; index++)
        {
            if (existing.Contains(ids[index])) continue;
            var savings = index >= SyntheticDataset.CustomerCount;
            var account = BankAccount.OpenAccount(SyntheticDataset.CustomerId(SyntheticDataset.AccountOwner(index)),
                savings ? AccountType.Savings : AccountType.Current, savings ? "DEMO-SAVINGS" : "DEMO-CURRENT",
                savings ? "Synthetic savings" : "Synthetic current", currency, "DEMO",
                "Personal banking", new(15000m, currency), new(50000m, currency), SyntheticDataset.Source, now, ids[index]);
            account.ActivateAccount(new(true, true, now, "synthetic-eligibility"), SyntheticDataset.Source, now);
            database.Accounts.Add(account);
        }
    }
}
