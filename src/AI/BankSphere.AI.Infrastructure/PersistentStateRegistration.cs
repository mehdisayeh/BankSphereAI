using BankSphere.AI.Application;
using BankSphere.AI.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Data.SqlClient;
using System.Security.Cryptography.X509Certificates;

namespace BankSphere.AI.Infrastructure;

public static class PersistentStateRegistration
{
    public static void AddPersistentAgentState(this IHostApplicationBuilder builder)
    {
        builder.Services.AddScoped<WorkflowCheckpointService>();
        var connection = builder.Configuration.GetConnectionString("ai-state");
        if (string.IsNullOrWhiteSpace(connection))
        {
            if (!builder.Environment.IsDevelopment())
                builder.Services.AddHealthChecks().AddCheck("ai-state-sql",
                    () => HealthCheckResult.Unhealthy("AI state connection is not configured."), tags: ["ready"]);
            builder.Services.AddSingleton<IWorkflowCheckpointRepository>(services => builder.Environment.IsDevelopment()
                && !string.IsNullOrWhiteSpace(services.GetRequiredService<IConfiguration>()["BankingAi:WorkflowCheckpointDirectory"])
                ? new WorkflowCheckpointRepository(services.GetRequiredService<IConfiguration>())
                : new UnavailableCheckpointRepository());
            return;
        }

        var settings = builder.Configuration.GetSection("BankingState");
        var policy = new PersistentStatePolicy(settings.GetValue("SessionLifetime", TimeSpan.FromDays(1)),
            settings.GetValue("ApprovalLifetime", TimeSpan.FromDays(2)), settings.GetValue("CleanupInterval", TimeSpan.FromMinutes(15)),
            settings.GetValue<TimeSpan?>("TerminalHistoryRetention"));
        if (policy.SessionLifetime <= TimeSpan.Zero || policy.SessionLifetime > TimeSpan.FromDays(30)
            || policy.ApprovalLifetime <= TimeSpan.Zero || policy.ApprovalLifetime > TimeSpan.FromDays(30)
            || policy.CleanupInterval < TimeSpan.FromSeconds(10) || policy.CleanupInterval > TimeSpan.FromDays(1)
            || policy.TerminalHistoryRetention is { } history && (history < TimeSpan.FromDays(1) || history > TimeSpan.FromDays(36500)))
            throw new InvalidOperationException("Invalid AI state retention configuration.");

        var database = new SqlConnectionStringBuilder(connection);
        var encryption = builder.Services.AddDataProtection().SetApplicationName("BankSphereAI.PersistentState");
        if (settings["KeyDirectory"] is { Length: > 0 } directory)
            encryption.PersistKeysToFileSystem(new DirectoryInfo(Path.GetFullPath(directory)));
        if (settings["KeyCertificatePath"] is { Length: > 0 } certificate)
            encryption.ProtectKeysWithCertificate(X509CertificateLoader.LoadPkcs12FromFile(certificate, settings["KeyCertificatePassword"]));
        else if (builder.Environment.IsDevelopment() && OperatingSystem.IsWindows())
            encryption.ProtectKeysWithDpapi();
        else if (!builder.Environment.IsDevelopment())
            throw new InvalidOperationException("AI state requires a protected key ring.");
        if (!builder.Environment.IsDevelopment() && (database.Encrypt == SqlConnectionEncryptOption.Optional || database.TrustServerCertificate
            || string.IsNullOrWhiteSpace(settings["KeyDirectory"])))
            throw new InvalidOperationException("AI state requires SQL Server TLS verification and a persistent shared key ring.");

        builder.Services.AddSingleton(new SqlStateConnection(database.ConnectionString));
        builder.Services.AddSingleton(policy);
        builder.Services.AddSingleton(settings.Get<HumanApprovalGrants>() ?? new HumanApprovalGrants());
        builder.Services.AddSingleton<SqlAgentState>();
        builder.Services.AddSingleton<IWorkflowCheckpointRepository>(sp => sp.GetRequiredService<SqlAgentState>());
        builder.Services.AddSingleton<IWorkflowStateRepository>(sp => sp.GetRequiredService<SqlAgentState>());
        builder.Services.AddSingleton<IWorkflowExecutionHistory>(sp => sp.GetRequiredService<SqlAgentState>());
        builder.Services.AddSingleton<IApprovalRepository>(sp => sp.GetRequiredService<SqlAgentState>());
        builder.Services.AddSingleton<IAgentSessionRepository>(sp => sp.GetRequiredService<SqlAgentState>());
        builder.Services.AddScoped<HumanApprovalService>();
        builder.Services.AddScoped<AgentSessionService>();
        builder.Services.AddHostedService<SessionCleanupWorker>();
        builder.Services.AddHealthChecks().AddCheck<SqlStateHealthCheck>("ai-state-sql", tags: ["ready"],
            timeout: TimeSpan.FromSeconds(5));

        if (builder.Configuration.GetConnectionString("ai-execution-cache") is { Length: > 0 } redis)
        {
            builder.Services.AddStackExchangeRedisCache(options => { options.Configuration = redis; options.InstanceName = "banksphere:ai:"; });
            builder.Services.AddSingleton<IWorkflowExecutionContextCache, RedisExecutionContext>();
        }
    }

    private sealed class UnavailableCheckpointRepository : IWorkflowCheckpointRepository
    {
        public Task<WorkflowCheckpoint?> GetAsync(Guid caseId, CancellationToken cancellationToken) =>
            throw new InvestigationWorkflowException(503, "workflow.checkpoint_unavailable");

        public Task<bool> TrySaveAsync(WorkflowCheckpoint checkpoint, long? expectedRevision, CancellationToken cancellationToken) =>
            throw new InvestigationWorkflowException(503, "workflow.checkpoint_unavailable");
    }
}

internal sealed partial class RedisExecutionContext(IDistributedCache cache, ILogger<RedisExecutionContext> logger) : IWorkflowExecutionContextCache
{
    public async Task UpdateAsync(WorkflowStatus status, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        try
        {
            var key = $"execution:{status.ExecutionId:N}";
            if (status.State == WorkflowState.Running)
                await cache.SetStringAsync(key, status.CurrentStep ?? "running",
                    new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(12) }, timeout.Token);
            else
                await cache.RemoveAsync(key, timeout.Token);
        }
        catch (Exception error) when (error is OperationCanceledException or StackExchange.Redis.RedisException)
        {
            CacheUnavailable(logger);
        }
    }

    [LoggerMessage(EventId = 930, Level = LogLevel.Warning, Message = "AI execution hints could not be updated in Redis")]
    private static partial void CacheUnavailable(ILogger logger);
}

internal sealed partial class SessionCleanupWorker(IAgentSessionRepository sessions, SqlAgentState state, PersistentStatePolicy policy,
    TimeProvider clock, ILogger<SessionCleanupWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(policy.CleanupInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var now = clock.GetUtcNow();
                await sessions.PurgeExpiredAsync(now, stoppingToken);
                if (policy.TerminalHistoryRetention is { } retention)
                    await state.PurgeTerminalHistoryAsync(now - retention, stoppingToken);
            }
            catch (Exception error) when (error is SqlException or TimeoutException)
            {
                CleanupUnavailable(logger);
            }
        }
    }

    [LoggerMessage(EventId = 931, Level = LogLevel.Warning, Message = "Expired AI session cleanup could not reach SQL Server")]
    private static partial void CleanupUnavailable(ILogger logger);
}

internal sealed record SqlStateConnection(string ConnectionString);

internal sealed class SqlStateHealthCheck(SqlAgentState state) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await state.ProbeAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception error) when (error is SqlException or TimeoutException)
        {
            return HealthCheckResult.Unhealthy("AI state storage is unavailable.");
        }
    }
}
