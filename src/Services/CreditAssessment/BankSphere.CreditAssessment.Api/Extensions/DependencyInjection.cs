using BankSphere.SharedKernel;
using BankSphere.Persistence;
using BankSphere.CreditAssessment.Application;
using BankSphere.CreditAssessment.Infrastructure;
using BankSphere.Security;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.CreditAssessment.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        builder.Services.AddScoped<IMutationOutcomeStore, SqlMutationOutcomeStore<CreditAssessmentDbContext>>();
        builder.Services.AddBankingMutationRetention(builder.Configuration);
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<CreditAssessmentDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "credit")));
        builder.Services.AddScoped<WorkflowCommandHandler>();
        builder.Services.AddScoped<WorkflowQueryHandler>();
        builder.Services.AddScoped<ICreditApplicationRepository, CreditApplicationRepository>();
        var policy = builder.Configuration.GetSection("Credit:FinancialCalculation");
        if (policy["Version"] is { } version)
            builder.Services.AddSingleton<BankSphere.CreditAssessment.Domain.ICreditAssessmentPolicy>(
                new FinancialCalculationPolicy(version, policy.GetValue<bool?>("IncludeHousing")
                    ?? throw new InvalidOperationException("Set Credit:FinancialCalculation:IncludeHousing.")));
        builder.Services.AddScoped<SubmitCreditApplicationHandler>();
        builder.Services.AddScoped<GetCreditApplicationStatusHandler>();
        builder.Services.AddScoped<ListCreditApplicationsHandler>();
        builder.Services.AddHttpClient<ICreditCustomerGateway, CreditCustomerGateway>(client =>
        {
            client.BaseAddress = new Uri(builder.Configuration["Services:Customers"] ?? "http://localhost:5101");
            client.Timeout = TimeSpan.FromSeconds(10);
        }).AddHttpMessageHandler<BearerForwardingHandler>();
        builder.Services.AddSqlReadinessCheck<CreditAssessmentDbContext>();
        return builder;
    }
}
