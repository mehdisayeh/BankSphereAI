using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.FraudInvestigation.Domain;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.FraudInvestigation.Infrastructure;

public sealed class OpenMonitoredCase(FraudInvestigationDbContext database, TimeProvider clock) : IIntegrationConsumer
{
    private const string Category = "TRANSACTION-MONITORING";

    public Task HandleAsync(EventEnvelope message, CancellationToken cancellationToken) =>
        database.ProcessOnceAsync(message, async token =>
        {
            var signal = message.Read<SuspiciousTransactionDetected>();
            if (signal.TransactionId == Guid.Empty || signal.CustomerId == Guid.Empty || signal.AccountId == Guid.Empty
                || signal.Amount <= 0 || signal.RiskScore is < 0 or > 100 || string.IsNullOrWhiteSpace(signal.Rule))
                throw new JsonException("Invalid suspicious transaction data.");

            await database.AcquireLockAsync($"banksphere-monitored-case:{signal.TransactionId:D}", token);
            if (await database.Cases.AnyAsync(item => item.TransactionId == signal.TransactionId
                && item.Category == Category && item.IsActive, token)) return;

            var now = clock.GetUtcNow();
            var currency = new Currency(signal.Currency);
            var investigation = FraudCase.OpenInvestigation(signal.CustomerId, signal.AccountId, signal.TransactionId,
                "Transaction anomaly", Category, FraudSeverity.High, 2, "TransactionMonitoring",
                message.OccurredAtUtc, signal.RiskScore, "High", "Transaction monitoring flagged this synthetic transaction.",
                new(signal.Amount, currency), new(signal.Amount, currency), "transaction-monitoring", now.AddDays(2), now);
            investigation.AddFraudIndicator(signal.Rule, FraudSeverity.High, $"event:{message.Id:D}", now);
            database.Cases.Add(investigation);
            var created = new FraudInvestigationCreated(investigation.Id, signal.TransactionId,
                investigation.RiskLevel, investigation.Severity.ToString());
            database.Enqueue(EventEnvelope.Create(Guid.NewGuid(), BankingEvents.FraudInvestigationCreated,
                JsonSerializer.Serialize(created), now, message));
        }, cancellationToken);
}
