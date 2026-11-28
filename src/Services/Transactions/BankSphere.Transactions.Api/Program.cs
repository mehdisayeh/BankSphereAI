using BankSphere.Transactions.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Transactions.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
if (app.Configuration.GetValue<bool>("Database:SeedSynthetic"))
{
    // Initialize the trace listener before seed events are written during startup.
    _ = app.Services.GetRequiredService<TracerProvider>();
}
await app.InitializeDatabaseAsync<TransactionsDbContext>(TransactionSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
