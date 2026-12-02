using BankSphere.Accounts.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Accounts.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_Accounts");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.AccountId, SyntheticDataset.AccountCount);
    await DevelopmentAccess.ExportAsync<AccountsDbContext>(app,
        database => database.Accounts.Where(row => ids.Contains(row.Id))
            .Select(row => new DevelopmentResource(row.Id, null, null, null)));
    return;
}
await app.InitializeDatabaseAsync<AccountsDbContext>(AccountSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
