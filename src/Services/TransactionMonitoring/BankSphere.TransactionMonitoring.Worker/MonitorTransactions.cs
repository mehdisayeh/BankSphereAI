using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.Persistence;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using StackExchange.Redis;

namespace BankSphere.TransactionMonitoring.Worker;

public sealed class MonitorTransactions(MonitoringDbContext database, MonitoringRules rules, TimeProvider clock) : IIntegrationConsumer
{
    public Task HandleAsync(EventEnvelope message, CancellationToken cancellationToken) =>
        database.ProcessOnceAsync(message, async token =>
        {
            var transaction = message.Read<TransactionCreatedData>();
            if (transaction.SchemaVersion != 1 || transaction.TransactionId == Guid.Empty || transaction.AccountId == Guid.Empty
                || transaction.CustomerId == Guid.Empty || transaction.Amount <= 0 || string.IsNullOrWhiteSpace(transaction.Currency))
                throw new JsonException("Invalid transaction event data.");

            var assessment = await rules.AssessAsync(transaction, token);
            if (assessment is null) return;

            var now = clock.GetUtcNow();
            var detected = new SuspiciousTransactionDetected(transaction.TransactionId, transaction.AccountId,
                transaction.CustomerId, transaction.Amount, transaction.Currency, assessment.Value.Rule, assessment.Value.Score);
            database.Enqueue(EventEnvelope.Create(Guid.NewGuid(), BankingEvents.SuspiciousTransactionDetected,
                JsonSerializer.Serialize(detected), now, message));
        }, cancellationToken);
}

public sealed partial class MonitoringRules(IDistributedCache cache, ILogger<MonitoringRules> logger)
{
    private const string CacheKey = "banksphere:monitoring:policy:v1";
    private static readonly RulePolicy DefaultPolicy = new(10000m, 2500m, 3500m);

    public async Task<(string Rule, decimal Score)?> AssessAsync(TransactionCreatedData transaction, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (transaction.Currency is not ("EUR" or "USD")) return null;
        var policy = await LoadPolicyAsync(token);
        return transaction switch
        {
            { SimulationScenarioId: "rapid-transfer", Amount: var amount } when amount >= policy.RapidTransfer =>
                ("SIMULATED_RAPID_TRANSFER", 86m),
            { SimulationScenarioId: "unusual-cash", Amount: var amount } when amount >= policy.UnusualCash =>
                ("SIMULATED_UNUSUAL_CASH", 90m),
            { Amount: var amount } when amount >= policy.HighValue => ("HIGH_VALUE", 82m),
            _ => null
        };
    }

    private async Task<RulePolicy> LoadPolicyAsync(CancellationToken token)
    {
        try
        {
            var cached = await cache.GetStringAsync(CacheKey, token);
            if (cached is not null && JsonSerializer.Deserialize<RulePolicy>(cached) is { } policy)
                return policy;
            await cache.SetStringAsync(CacheKey, JsonSerializer.Serialize(DefaultPolicy), new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10)
            }, token);
        }
        catch (Exception exception) when (exception is RedisException or JsonException)
        {
            LogCacheUnavailable(logger, exception);
        }
        return DefaultPolicy;
    }

    private sealed record RulePolicy(decimal HighValue, decimal RapidTransfer, decimal UnusualCash);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis policy cache unavailable. Using built-in monitoring thresholds.")]
    private static partial void LogCacheUnavailable(ILogger logger, Exception exception);
}

public sealed class RedisReadinessCheck(IDistributedCache cache) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await cache.GetAsync("banksphere:monitoring:health", cancellationToken).WaitAsync(cancellationToken);
        return HealthCheckResult.Healthy();
    }
}
