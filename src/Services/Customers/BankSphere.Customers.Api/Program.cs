using BankSphere.Customers.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Customers.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_Customers");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.CustomerId, SyntheticDataset.CustomerCount);
    await DevelopmentAccess.ExportAsync<CustomersDbContext>(app,
        database => database.Customers.Where(row => ids.Contains(row.Id))
            .Select(row => new DevelopmentResource(row.Id, null, null, null)));
    return;
}
await app.InitializeDatabaseAsync<CustomersDbContext>(CustomerSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
