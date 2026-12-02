using BankSphere.SharedKernel;
using BankSphere.Persistence;
using BankSphere.Customers.Application;
using BankSphere.Customers.Infrastructure;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Customers.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        builder.Services.AddScoped<IMutationOutcomeStore, SqlMutationOutcomeStore<CustomersDbContext>>();
        builder.Services.AddBankingMutationRetention(builder.Configuration);
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<CustomersDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "customers")));
        builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
        builder.Services.AddScoped<CreateCustomerHandler>();
        builder.Services.AddScoped<ListCustomersHandler>();
        builder.Services.AddScoped<GetCustomerByIdHandler>();
        builder.Services.AddScoped<UpdateCustomerContactHandler>();
        builder.Services.AddSqlReadinessCheck<CustomersDbContext>();
        builder.Services.AddScoped<GetCustomerEligibilityHandler>();
        return builder;
    }
}
