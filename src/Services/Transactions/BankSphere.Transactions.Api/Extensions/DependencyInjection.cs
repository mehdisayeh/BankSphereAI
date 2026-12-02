using BankSphere.EventBus;
using BankSphere.Persistence;
using BankSphere.Transactions.Application;
using BankSphere.Transactions.Infrastructure;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<TransactionsDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "transactions")));
        builder.Services.AddScoped<ITransactionRepository, TransactionRepository>();
        builder.Services.AddScoped<IFraudTransactionHistory, FraudTransactionHistoryReader>();
        builder.Services.AddScoped<IngestSimulationHandler>();
        builder.Services.AddScoped<ListTransactionsHandler>();
        builder.Services.AddHttpClient<ISimulatorAccountGateway, SimulatorAccountGateway>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["Services:Accounts"] ?? "http://localhost:5102");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).AddHttpMessageHandler<BearerForwardingHandler>();
        builder.Services.AddSqlReadinessCheck<TransactionsDbContext>();
        builder.Services.AddScoped<GetTransactionByIdHandler>();
        if (builder.Configuration.GetConnectionString("rabbitmq") is { Length: > 0 } broker)
        {
            builder.Services.AddRabbitEventBus(broker, requireReadiness: false)
                .AddOutboxDispatcher<TransactionsDbContext>(BankingEvents.TransactionCreated)
                .AddRabbitConsumer<MonitoringProjection>(BankingEvents.SuspiciousTransactionDetected, "transactions-monitoring")
                .AddRabbitConsumer<MonitoringProjection>(BankingEvents.FraudInvestigationCreated, "transactions-monitoring");
        }
        return builder;
    }
}
