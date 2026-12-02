using BankSphere.Persistence;
using BankSphere.Identity.Api;
using BankSphere.Identity.Api.Endpoints;
using BankSphere.Identity.Api.Extensions;
using BankSphere.Identity.Application;
using BankSphere.Identity.Infrastructure;
using BankSphere.Observability;
using BankSphere.ServiceDefaults;

var grantRole = args.Contains("--grant-role", StringComparer.Ordinal);
var developmentIdentity = args.Contains(DevelopmentAccess.IdentityCommand, StringComparer.Ordinal);
if (grantRole && developmentIdentity)
    throw new InvalidOperationException("Select a single Identity provisioning command.");
var builder = WebApplication.CreateBuilder(args.Where(argument => argument is not ("--grant-role" or DevelopmentAccess.IdentityCommand)).ToArray());
if (developmentIdentity)
    DevelopmentAccess.RequireLocalDatabase(builder.Environment, builder.Configuration, "BankSphere_Identity");
builder.AddIdentityServices();
builder.Services.AddAdministration(builder.Configuration);
builder.AddBankSphereSwagger();
var app = builder.Build();
if (developmentIdentity)
{
    await using var cliHost = app;
    await DevelopmentPersona.RunAsync(app);
    return;
}
await app.InitializeDatabaseAsync<IdentityDbContext>();
if (grantRole)
{
    await new IdentityInitializer(app.Services, app.Configuration).StartAsync(CancellationToken.None);
    await using (var scope = app.Services.CreateAsyncScope())
    {
        await scope.ServiceProvider.GetRequiredService<GrantRoleCommandHandler>().Handle(new(
            app.Configuration["Identity:Provisioning:Email"] ?? "", app.Configuration["Identity:Provisioning:Role"] ?? ""), CancellationToken.None);
    }
    await app.DisposeAsync();
    return;
}
app.UseIdentityApi();
app.UseBankSphereSwagger();
app.MapBankSphereHealthChecks();
app.MapIdentityEndpoints();
app.MapAdministration();
app.Run();
