using System.Diagnostics;
using System.Text.Json;

namespace BankSphere.EventBus;

public static class BankingEvents
{
    public const string TelemetryName = "BankSphere.Messaging";
    public const string TransactionCreated = "TransactionCreated.v1";
    public const string SuspiciousTransactionDetected = "SuspiciousTransactionDetected.v1";
    public const string FraudInvestigationCreated = "FraudInvestigationCreated.v1";

    internal static readonly string[] Routes =
        [TransactionCreated, SuspiciousTransactionDetected, FraudInvestigationCreated];

    public static readonly ActivitySource Traces = new(TelemetryName);
}

public sealed record TransactionCreatedData(Guid TransactionId, Guid AccountId, Guid CustomerId,
    decimal Amount, string Currency, string Source, string SimulatorBatchId, string SimulationScenarioId,
    int SchemaVersion);

public sealed record SuspiciousTransactionDetected(Guid TransactionId, Guid AccountId, Guid CustomerId,
    decimal Amount, string Currency, string Rule, decimal RiskScore);

public sealed record FraudInvestigationCreated(Guid CaseId, Guid TransactionId, string? RiskLevel = null, string? Severity = null);

public sealed record EventEnvelope(Guid Id, string Type, string Payload, DateTimeOffset OccurredAtUtc,
    string CorrelationId, Guid? CausationId, string? TraceParent, string? TraceState)
{
    public T Read<T>() => JsonSerializer.Deserialize<T>(Payload)
        ?? throw new JsonException($"Missing payload for {Type}.");

    public static EventEnvelope Create(Guid id, string type, string payload, DateTimeOffset occurredAt,
        EventEnvelope? cause = null)
    {
        var activity = Activity.Current;
        return new(id, type, payload, occurredAt,
            cause?.CorrelationId ?? activity?.TraceId.ToString() ?? id.ToString("N"),
            cause?.Id, activity?.Id ?? cause?.TraceParent, activity?.TraceStateString ?? cause?.TraceState);
    }

    public Activity? StartActivity(string operation, ActivityKind kind)
    {
        ActivityContext.TryParse(TraceParent, TraceState, isRemote: true, out var parent);
        var activity = BankingEvents.Traces.StartActivity(operation, kind, parent);
        activity?.SetTag("messaging.system", "rabbitmq");
        activity?.SetTag("messaging.destination.name", Type);
        activity?.SetTag("messaging.message.id", Id);
        activity?.SetTag("messaging.message.conversation_id", CorrelationId);
        activity?.SetTag("banksphere.messaging.causation_id", CausationId);
        return activity;
    }
}

public interface IEventBus
{
    Task PublishAsync(EventEnvelope message, CancellationToken cancellationToken);
}
