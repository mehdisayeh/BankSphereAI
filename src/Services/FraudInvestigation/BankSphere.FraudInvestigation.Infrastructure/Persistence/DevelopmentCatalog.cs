using BankSphere.Persistence;

namespace BankSphere.FraudInvestigation.Infrastructure;

public static class DevelopmentCatalog
{
    public static IQueryable<DevelopmentResource> CasesOnSeededParents(FraudInvestigationDbContext database)
    {
        var customers = DevelopmentAccess.FixtureIds(SyntheticDataset.CustomerId, SyntheticDataset.CustomerCount);
        var accounts = DevelopmentAccess.FixtureIds(SyntheticDataset.AccountId, SyntheticDataset.AccountCount);
        return database.Cases.Where(row => customers.Contains(row.CustomerId) && accounts.Contains(row.AccountId))
            .Select(row => new DevelopmentResource(row.Id, row.CustomerId, row.AccountId, row.TransactionId));
    }
}
