using BankSphere.SharedKernel;
using BankSphere.Persistence;
using BankSphere.Accounts.Application;
using BankSphere.Accounts.Infrastructure;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Accounts.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        builder.Services.AddScoped<IMutationOutcomeStore, SqlMutationOutcomeStore<AccountsDbContext>>();
        builder.Services.AddBankingMutationRetention(builder.Configuration);
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<AccountsDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "accounts")));
        builder.Services.AddScoped<IAccountRepository, AccountRepository>();
        builder.Services.AddScoped<OpenAccountHandler>();
        builder.Services.AddScoped<ChangeAccountLifecycleHandler>();
        builder.Services.AddSingleton<IAccountActivationEvidence, BankSphere.Accounts.Api.Endpoints.ConfiguredAccountActivationEvidence>();
        builder.Services.AddScoped<GetAccountByIdHandler>();
        builder.Services.AddScoped<ListAccountsHandler>();
        builder.Services.AddHttpClient<ICustomerEligibilityGateway, CustomerEligibilityGateway>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["Services:Customers"] ?? "http://localhost:5101");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).AddHttpMessageHandler<BearerForwardingHandler>();
        builder.Services.AddSqlReadinessCheck<AccountsDbContext>();
        return builder;
    }
}
