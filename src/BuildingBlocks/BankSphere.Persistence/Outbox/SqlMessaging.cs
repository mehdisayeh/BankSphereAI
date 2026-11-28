using BankSphere.EventBus;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BankSphere.Persistence;

public sealed class InboxMessage
{
    public Guid Id { get; set; }
    public DateTimeOffset ProcessedAtUtc { get; set; }
}

public static class SqlMessaging
{
    public static async Task ProcessOnceAsync(this OutboxDbContext database, EventEnvelope message,
        Func<CancellationToken, Task> handle, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.AcquireLockAsync($"banksphere-inbox:{message.Id:D}", cancellationToken);
        if (!await database.Set<InboxMessage>().AnyAsync(row => row.Id == message.Id, cancellationToken))
        {
            database.IncomingEvent = message;
            try
            {
                await handle(cancellationToken);
                database.Set<InboxMessage>().Add(new() { Id = message.Id, ProcessedAtUtc = DateTimeOffset.UtcNow });
                await database.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                database.IncomingEvent = null;
            }
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public static Task AcquireLockAsync(this DbContext database, string resource, CancellationToken cancellationToken) =>
        database.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=15000;
            IF @result < 0 THROW 51000, 'Could not acquire BankSphere application lock.', 1;
            """, cancellationToken);

    public static IServiceCollection AddOutboxDispatcher<TContext>(this IServiceCollection services, string route)
        where TContext : OutboxDbContext =>
        services.AddHostedService(provider => new OutboxDispatcher<TContext>(route,
            provider.GetRequiredService<IEventBus>(), provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<ILogger<OutboxDispatcher<TContext>>>()));
}

internal sealed partial class OutboxDispatcher<TContext>(string route, IEventBus bus, IServiceScopeFactory services,
    ILogger<OutboxDispatcher<TContext>> logger) : BackgroundService where TContext : OutboxDbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await DispatchAsync(stoppingToken))
                    await Task.Delay(500, stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogDispatchFailed(logger, route, exception);
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task<bool> DispatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.AcquireLockAsync($"banksphere-outbox:{route}", cancellationToken);
        var batch = await database.Set<OutboxMessage>()
            .Where(row => row.Type == route && row.PublishedAtUtc == null)
            .OrderBy(row => row.OccurredAtUtc).ThenBy(row => row.Id).Take(32).ToListAsync(cancellationToken);
        foreach (var row in batch)
        {
            await bus.PublishAsync(new(row.Id, row.Type, row.Payload, row.OccurredAtUtc,
                row.CorrelationId ?? row.Id.ToString("N"), row.CausationId, row.TraceParent, row.TraceState), cancellationToken);
            row.PublishedAtUtc = DateTimeOffset.UtcNow;
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return batch.Count == 32;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox dispatch for {EventType} failed and will retry")]
    private static partial void LogDispatchFailed(ILogger logger, string eventType, Exception exception);
}
