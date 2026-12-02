using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.Persistence;
using BankSphere.CreditAssessment.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_CreditAssessment");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    var ids = DevelopmentAccess.FixtureIds(SyntheticDataset.CreditApplicationId, DevelopmentSeed.Count);
    await DevelopmentAccess.ExportAsync<CreditAssessmentDbContext>(app,
        database => database.Applications.Where(row => ids.Contains(row.Id) && row.SubmissionChannel == SyntheticDataset.Source)
            .Select(row => new DevelopmentResource(row.Id, row.CustomerId, null, null)));
    return;
}
await app.InitializeDatabaseAsync<CreditAssessmentDbContext>(DevelopmentSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
