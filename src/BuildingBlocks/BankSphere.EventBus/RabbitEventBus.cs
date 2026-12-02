using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;

namespace BankSphere.EventBus;

public sealed class RabbitEventBus(Uri address) : IEventBus, IAsyncDisposable
{
    private const string Exchange = "banksphere.events";
    private const string DeadLetters = "banksphere.dead-letters";
    private readonly ConnectionFactory factory = new() { Uri = address, AutomaticRecoveryEnabled = false };
    private readonly SemaphoreSlim publishLock = new(1);
    private IConnection? publisher;
    private IChannel? publishingChannel;
    private bool disposed;

    public async Task PublishAsync(EventEnvelope message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        await publishLock.WaitAsync(cancellationToken);
        try
        {
            if (publishingChannel is not { IsOpen: true })
            {
                await ResetPublisherAsync();
                publisher = await factory.CreateConnectionAsync(cancellationToken);
                publishingChannel = await publisher.CreateChannelAsync(new CreateChannelOptions(true, true), cancellationToken);
                await DeclareAsync(publishingChannel, cancellationToken);
            }

            using var activity = message.StartActivity($"{message.Type} publish", ActivityKind.Producer);
            var outgoing = message with
            {
                TraceParent = activity?.Id ?? message.TraceParent,
                TraceState = activity?.TraceStateString ?? message.TraceState
            };
            await publishingChannel.BasicPublishAsync(Exchange, message.Type, mandatory: true,
                new BasicProperties
                {
                    Persistent = true, ContentType = "application/json", Type = message.Type,
                    CorrelationId = message.CorrelationId, MessageId = message.Id.ToString("D")
                }, JsonSerializer.SerializeToUtf8Bytes(outgoing), cancellationToken);
        }
        catch
        {
            await ResetPublisherAsync();
            throw;
        }
        finally
        {
            publishLock.Release();
        }
    }

    internal Task<IConnection> ConnectAsync(CancellationToken cancellationToken) =>
        factory.CreateConnectionAsync(cancellationToken);

    internal static async Task DeclareAsync(IChannel channel, CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
        await channel.ExchangeDeclareAsync(DeadLetters, ExchangeType.Direct, durable: true, cancellationToken: cancellationToken);
        foreach (var (route, queue) in BankingEvents.Routes.Select(route => (route, QueueName(route))).Concat(new[]
        {
            (BankingEvents.SuspiciousTransactionDetected, QueueName(BankingEvents.SuspiciousTransactionDetected, "transactions-monitoring")),
            (BankingEvents.FraudInvestigationCreated, QueueName(BankingEvents.FraudInvestigationCreated, "transactions-monitoring"))
        }))
        {
            var dead = queue + ".dead";
            await channel.QueueDeclareAsync(dead, true, false, false,
                new Dictionary<string, object?> { ["x-queue-type"] = "quorum" }, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(dead, DeadLetters, queue == QueueName(route) ? route : queue, cancellationToken: cancellationToken);
            var arguments = new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-delivery-limit"] = 5,
                ["x-dead-letter-exchange"] = DeadLetters,
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish"
            };
            if (queue != QueueName(route)) arguments["x-dead-letter-routing-key"] = queue;
            await channel.QueueDeclareAsync(queue, true, false, false, arguments, cancellationToken: cancellationToken);
            await channel.QueueBindAsync(queue, Exchange, route, cancellationToken: cancellationToken);
        }
    }

    public static string QueueName(string route, string? subscription = null) =>
        subscription is null ? "banksphere." + route : $"banksphere.{route}.{subscription}";

    private async ValueTask ResetPublisherAsync()
    {
        var channel = publishingChannel;
        var connection = publisher;
        publishingChannel = null;
        publisher = null;
        try
        {
            if (channel is not null) await channel.DisposeAsync();
        }
        finally
        {
            if (connection is not null) await connection.DisposeAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        await ResetPublisherAsync();
        publishLock.Dispose();
    }
}

public interface IIntegrationConsumer
{
    Task HandleAsync(EventEnvelope message, CancellationToken cancellationToken);
}

public sealed partial class RabbitEventConsumer<THandler>(string route, string? subscription, RabbitEventBus bus, IServiceScopeFactory services,
    ILogger<RabbitEventConsumer<THandler>> logger) : BackgroundService where THandler : class, IIntegrationConsumer
{
    private static readonly Func<ILogger, string, Guid, Guid?, IDisposable?> DeliveryScope =
        LoggerMessage.DefineScope<string, Guid, Guid?>("Correlation {CorrelationId}, event {EventId}, cause {CausationId}");
    private static readonly Meter Metrics = new(BankingEvents.TelemetryName);
    private static readonly Counter<long> Processed = Metrics.CreateCounter<long>("banksphere.events.processed");
    private static readonly Counter<long> Failed = Metrics.CreateCounter<long>("banksphere.events.failed");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await bus.ConnectAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await RabbitEventBus.DeclareAsync(channel, stoppingToken);
                while (!stoppingToken.IsCancellationRequested)
                {
                    var delivery = await channel.BasicGetAsync(RabbitEventBus.QueueName(route, subscription), autoAck: false, stoppingToken);
                    if (delivery is null)
                    {
                        await Task.Delay(250, stoppingToken);
                        continue;
                    }

                    bool requeue;
                    try
                    {
                        var message = JsonSerializer.Deserialize<EventEnvelope>(delivery.Body.Span);
                        if (message is null || message.Id == Guid.Empty || message.Type != route ||
                            string.IsNullOrWhiteSpace(message.CorrelationId))
                            throw new JsonException("Invalid event envelope.");
                        using var activity = message.StartActivity($"{route} process", ActivityKind.Consumer);
                        using var loggingScope = DeliveryScope(logger,
                            message.CorrelationId, message.Id, message.CausationId);
                        await using var scope = services.CreateAsyncScope();
                        await scope.ServiceProvider.GetRequiredService<THandler>().HandleAsync(message, stoppingToken);
                        Processed.Add(1, new KeyValuePair<string, object?>("event.type", route));
                        LogProcessed(logger, route);
                    }
                    catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                    {
                        requeue = exception is not JsonException;
                        Failed.Add(1, new KeyValuePair<string, object?>("event.type", route));
                        LogDeliveryFailed(logger, route, requeue, exception);
                        if (requeue) await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                        await channel.BasicRejectAsync(delivery.DeliveryTag, requeue, stoppingToken);
                        continue;
                    }

                    await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                LogConnectionFailed(logger, route, exception);
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Processed {EventType}")]
    private static partial void LogProcessed(ILogger logger, string eventType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to process {EventType}. Retry requested: {Retry}")]
    private static partial void LogDeliveryFailed(ILogger logger, string eventType, bool retry, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RabbitMQ subscription for {EventType} disconnected")]
    private static partial void LogConnectionFailed(ILogger logger, string eventType, Exception exception);
}

public static class RabbitMessagingRegistration
{
    public static IServiceCollection AddRabbitEventBus(this IServiceCollection services, string connection) =>
        services.AddRabbitEventBus(connection, requireReadiness: true);

    public static IServiceCollection AddRabbitEventBus(this IServiceCollection services, string connection, bool requireReadiness)
    {
        services.AddSingleton(_ => new RabbitEventBus(new Uri(connection)));
        services.AddSingleton<IEventBus>(provider => provider.GetRequiredService<RabbitEventBus>());
        services.AddHealthChecks().Add(new HealthCheckRegistration("rabbitmq",
            _ => new RabbitHealthCheck(new Uri(connection)), failureStatus: null,
            tags: requireReadiness ? ["ready"] : [], timeout: TimeSpan.FromSeconds(5)));
        return services;
    }

    public static IServiceCollection AddRabbitConsumer<THandler>(this IServiceCollection services, string route, string? subscription = null)
        where THandler : class, IIntegrationConsumer
    {
        services.AddScoped<THandler>();
        services.AddSingleton<IHostedService>(provider => new RabbitEventConsumer<THandler>(route, subscription,
            provider.GetRequiredService<RabbitEventBus>(), provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<ILogger<RabbitEventConsumer<THandler>>>()));
        return services;
    }

    private sealed class RabbitHealthCheck(Uri address) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            // The client can finish its handshake after cancellation. Keep connection disposal
            // with the handshake task while letting the HTTP probe honor its own deadline.
            await ProbeConnectionAsync(cancellationToken).WaitAsync(cancellationToken);
            return HealthCheckResult.Healthy();
        }

        private async Task ProbeConnectionAsync(CancellationToken cancellationToken)
        {
            var factory = new ConnectionFactory
            {
                Uri = address,
                AutomaticRecoveryEnabled = false,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(3),
                HandshakeContinuationTimeout = TimeSpan.FromSeconds(3)
            };
            await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        }
    }
}
