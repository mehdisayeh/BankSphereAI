using BankSphere.Customers.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Customers.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
await app.InitializeDatabaseAsync<CustomersDbContext>(CustomerSeed.LoadAsync);
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
