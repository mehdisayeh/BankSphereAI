using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public sealed record MonitoringAlert(Guid Id, Guid TransactionId, Guid AccountId, Guid CustomerId,
    DateTimeOffset DetectedAtUtc, string Rule, decimal RiskScore);

public sealed record MonitoringCaseLink(Guid CaseId, Guid AlertId, Guid TransactionId, DateTimeOffset CreatedAtUtc,
    string? RiskLevel, string? Severity);

public sealed class MonitoringProjection(TransactionsDbContext database) : IIntegrationConsumer
{
    public Task HandleAsync(EventEnvelope message, CancellationToken cancellationToken) =>
        database.ProcessOnceAsync(message, async ct =>
        {
            switch (message.Type)
            {
                case BankingEvents.SuspiciousTransactionDetected:
                    var detection = message.Read<SuspiciousTransactionDetected>();
                    if (detection.TransactionId == Guid.Empty || detection.AccountId == Guid.Empty
                        || detection.CustomerId == Guid.Empty || detection.RiskScore is < 0 or > 100
                        || string.IsNullOrWhiteSpace(detection.Rule) || detection.Rule.Length > 100)
                        throw new JsonException("Invalid monitoring detection.");
                    database.Alerts.Add(new(message.Id, detection.TransactionId, detection.AccountId,
                        detection.CustomerId, message.OccurredAtUtc, detection.Rule, detection.RiskScore));
                    break;
                case BankingEvents.FraudInvestigationCreated:
                    var investigation = message.Read<FraudInvestigationCreated>();
                    if (investigation.TransactionId == Guid.Empty || investigation.CaseId == Guid.Empty
                        || message.CausationId is not { } alertId || alertId == Guid.Empty
                        || investigation.RiskLevel?.Length > 100 || investigation.Severity?.Length > 100)
                        throw new JsonException("Invalid monitoring case outcome.");
                    await database.AcquireLockAsync($"banksphere-alert-case:{investigation.CaseId:D}", ct);
                    if (!await database.MonitoringCases.AnyAsync(row => row.CaseId == investigation.CaseId, ct))
                        database.MonitoringCases.Add(new(investigation.CaseId, alertId, investigation.TransactionId,
                            message.OccurredAtUtc, investigation.RiskLevel, investigation.Severity));
                    break;
                default:
                    throw new JsonException("Unsupported monitoring event.");
            }
        }, cancellationToken);
}
