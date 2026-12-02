using BankSphere.FraudInvestigation.Infrastructure;
using BankSphere.Persistence;
using BankSphere.FraudInvestigation.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_FraudInvestigation");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    await DevelopmentAccess.ExportAsync<FraudInvestigationDbContext>(app, DevelopmentCatalog.CasesOnSeededParents);
    return;
}
await app.InitializeDatabaseAsync<FraudInvestigationDbContext>();
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
