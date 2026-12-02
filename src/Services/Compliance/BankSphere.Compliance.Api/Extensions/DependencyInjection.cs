using BankSphere.SharedKernel;
using BankSphere.Persistence;
using BankSphere.Compliance.Application;
using BankSphere.Compliance.Infrastructure;
using BankSphere.ServiceDefaults;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Compliance.Api.Extensions;

public static class DependencyInjection
{
    public static WebApplicationBuilder AddBankingServices(this WebApplicationBuilder builder)
    {
        builder.AddBankingApi();
        builder.Services.AddScoped<IMutationOutcomeStore, SqlMutationOutcomeStore<ComplianceDbContext>>();
        builder.Services.AddBankingMutationRetention(builder.Configuration);
        var connection = builder.Configuration.GetConnectionString("Banking")
            ?? throw new InvalidOperationException("Configure ConnectionStrings:Banking for the banking API.");
        builder.Services.AddDbContext<ComplianceDbContext>(options => options.UseSqlServer(connection,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "compliance")));
        builder.Services.AddScoped<WorkflowCommandHandler>();
        builder.Services.AddScoped<IComplianceRepository, ComplianceRepository>();
        builder.Services.AddScoped<OpenComplianceCaseHandler>();
        builder.Services.AddScoped<GetComplianceCaseHandler>();
        builder.Services.AddScoped<ListComplianceCasesHandler>();
        builder.Services.AddSqlReadinessCheck<ComplianceDbContext>();
        return builder;
    }
}
