using BankSphere.Accounts.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Accounts.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
await app.InitializeDatabaseAsync<AccountsDbContext>(AccountSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
