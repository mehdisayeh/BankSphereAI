using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace BankSphere.Persistence;

public static class SqlReadinessRegistration
{
    public static IServiceCollection AddSqlReadinessCheck<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.AddHealthChecks().AddCheck<SqlReadinessCheck<TContext>>(
            "sql", tags: ["ready"], timeout: TimeSpan.FromSeconds(5));
        return services;
    }

    private sealed class SqlReadinessCheck<TContext>(IServiceScopeFactory services) : IHealthCheck
        where TContext : DbContext
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        {
            // Keep the scope alive until SqlClient finishes canceling its command.
            await QueryDatabaseAsync(cancellationToken).WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }

        private async Task QueryDatabaseAsync(CancellationToken cancellationToken)
        {
            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<TContext>();
            await database.Database.ExecuteSqlRawAsync("SELECT 1", cancellationToken);
        }
    }
}
