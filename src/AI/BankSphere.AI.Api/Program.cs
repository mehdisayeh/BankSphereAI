using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();

builder.AddBankSphereSwagger();
var app = builder.Build();
app.UseExceptionHandler();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapGet("/", () => TypedResults.Ok(new { service = "BankSphere AI", status = "ready" }));
app.Run();
