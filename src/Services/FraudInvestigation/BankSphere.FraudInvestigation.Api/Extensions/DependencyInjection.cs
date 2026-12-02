using BankSphere.SharedKernel;
using BankSphere.EventBus;
using BankSphere.Persistence;
using BankSphere.FraudInvestigation.Application;
using BankSphere.FraudInvestigation.Infrastructure;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.FraudInvestigation.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        builder.Services.AddScoped<IMutationOutcomeStore, SqlMutationOutcomeStore<FraudInvestigationDbContext>>();
        builder.Services.AddBankingMutationRetention(builder.Configuration);
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<FraudInvestigationDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "fraudinvestigation")));
        builder.Services.AddScoped<WorkflowCommandHandler>();
        builder.Services.AddScoped<WorkflowQueryHandler>();
        builder.Services.AddScoped<IFraudCaseRepository, FraudCaseRepository>();
        builder.Services.AddScoped<OpenFraudInvestigationHandler>();
        builder.Services.AddScoped<GetFraudInvestigationHandler>();
        builder.Services.AddScoped<ListFraudInvestigationsHandler>();
        builder.Services.AddScoped<RequestFraudReviewHandler>();
        builder.Services.AddScoped<FraudEvidenceHandler>();
        builder.Services.AddScoped<RecordFraudDecisionHandler>();
        builder.Services.AddHttpClient<IInvestigationTransactions, InvestigationTransactions>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["Services:Transactions"] ?? "http://localhost:5103");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).AddHttpMessageHandler<BearerForwardingHandler>();
        builder.Services.AddSqlReadinessCheck<FraudInvestigationDbContext>();
        if (builder.Configuration.GetConnectionString("rabbitmq") is { Length: > 0 } broker)
        {
            builder.Services.AddRabbitEventBus(broker)
                .AddRabbitConsumer<OpenMonitoredCase>(BankingEvents.SuspiciousTransactionDetected)
                .AddOutboxDispatcher<FraudInvestigationDbContext>(BankingEvents.FraudInvestigationCreated);
        }
        return builder;
    }
}
