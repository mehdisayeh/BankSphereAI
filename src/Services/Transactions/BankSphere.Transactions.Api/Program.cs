using BankSphere.Transactions.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Transactions.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;
using OpenTelemetry.Trace;

var catalog = args.Contains(DevelopmentAccess.CatalogCommand, StringComparer.Ordinal);
var builder = WebApplication.CreateBuilder(args.Where(argument => argument != DevelopmentAccess.CatalogCommand).ToArray());
if (catalog)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_Transactions");
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (catalog)
{
    await using var catalogHost = app;
    var customers = DevelopmentAccess.FixtureIds(SyntheticDataset.CustomerId, SyntheticDataset.CustomerCount);
    var accounts = DevelopmentAccess.FixtureIds(SyntheticDataset.AccountId, SyntheticDataset.AccountCount);
    await DevelopmentAccess.ExportAsync<TransactionsDbContext>(app,
        database => database.Transactions.Where(row => row.IsSynthetic && customers.Contains(row.CustomerId) && accounts.Contains(row.AccountId))
            .Select(row => new DevelopmentResource(row.Id, row.CustomerId, row.AccountId, null)));
    return;
}
if (app.Configuration.GetValue<bool>("Database:SeedSynthetic"))
{
    // Initialize the trace listener before seed events are written during startup.
    _ = app.Services.GetRequiredService<TracerProvider>();
}
var demoDate = SyntheticDataset.DemoActivityDate(app.Environment, app.Configuration);
await app.InitializeDatabaseAsync<TransactionsDbContext>(async (database, cancellationToken) =>
{
    await TransactionSeed.LoadAsync(database, cancellationToken);
    if (demoDate is { } date)
        await TransactionSeed.LoadDemoActivityAsync(database, date, cancellationToken);
});
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
