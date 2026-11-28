using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.Persistence;
using BankSphere.CreditAssessment.Api.Extensions;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddBankingServices();

builder.AddBankSphereSwagger();
var app = builder.Build();
await app.InitializeDatabaseAsync<CreditAssessmentDbContext>();
app.UseBankingApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapBankingEndpoints();
app.Run();
