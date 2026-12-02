using BankSphere.Compliance.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Compliance.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_Compliance");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.ComplianceCaseId, DevelopmentSeed.Count);
    await DevelopmentAccess.ExportAsync<ComplianceDbContext>(app,
        database => database.Cases.Where(row => ids.Contains(row.Id) && row.ScreeningSource == SyntheticDataset.Source)
            .Select(row => new DevelopmentResource(row.Id, row.CustomerId, null, null)));
    return;
}
await app.InitializeDatabaseAsync<ComplianceDbContext>(DevelopmentSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
