using BankSphere.Compliance.Infrastructure;
using BankSphere.Persistence;
using BankSphere.Compliance.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
await app.InitializeDatabaseAsync<ComplianceDbContext>();
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
