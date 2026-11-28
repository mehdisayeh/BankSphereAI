using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.Persistence;
using BankSphere.SharedKernel;
using BankSphere.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public static class TransactionSeed
{
    public static async Task LoadAsync(TransactionsDbContext database, CancellationToken cancellationToken)
    {
        const int batchSize = 200;
        for (var start = 0; start < SyntheticDataset.TransactionCount; start += batchSize)
        {
            var indices = Enumerable.Range(start, Math.Min(batchSize, SyntheticDataset.TransactionCount - start)).ToArray();
            await database.SeedBatchAsync(token => StageAsync(database, indices, token), cancellationToken);
        }
    }

    private static async Task StageAsync(TransactionsDbContext database, int[] indices, CancellationToken cancellationToken)
    {
        var ids = indices.Select(SyntheticDataset.TransactionId).ToArray();
        var existing = (await database.Transactions.Where(row => ids.Contains(row.Id))
            .Select(row => row.Id).ToListAsync(cancellationToken)).ToHashSet();
        var currency = new Currency("EUR");
        foreach (var index in indices)
        {
            var id = SyntheticDataset.TransactionId(index);
            if (existing.Contains(id)) continue;
            var random = new Random(8020 + index);
            var scenario = index % 400 == 0 ? (index / 400) switch
            {
                0 or 3 => "high-value",
                1 or 4 => "rapid-transfer",
                _ => "unusual-cash"
            } : "routine";
            var type = scenario switch
            {
                "high-value" or "rapid-transfer" => TransactionType.BankTransfer,
                "unusual-cash" => TransactionType.CashWithdrawal,
                _ => (TransactionType)random.Next(0, 5)
            };
            var amount = new Money(scenario switch
            {
                "high-value" => 12000m + random.Next(3000),
                "rapid-transfer" => 3000m + random.Next(800),
                "unusual-cash" => 4200m + random.Next(800),
                _ => random.Next(250, 260000) / 100m
            }, currency);
            var accountIndex = random.Next(SyntheticDataset.AccountCount);
            var date = SyntheticDataset.Epoch.AddMonths(2).AddMinutes(index * 19);
            var reference = string.Create(CultureInfo.InvariantCulture, $"DEMO-TXN-{index:D4}");
            var merchant = type == TransactionType.CardPayment
                ? new MerchantDetails("Example Market", "5411", "FR", "Example Borough") : null;
            var channel = type == TransactionType.CashWithdrawal ? "ATM" : "Online";
            var record = new SimulatorRecord(SyntheticDataset.Source, reference, SyntheticDataset.AccountId(accountIndex),
                SyntheticDataset.CustomerId(SyntheticDataset.AccountOwner(accountIndex)), type, TransactionStatus.Booked,
                type == TransactionType.Deposit ? TransactionDirection.Credit : TransactionDirection.Debit,
                amount, new(amount.Amount, currency), null, date, date, DateOnly.FromDateTime(date.UtcDateTime), merchant, null,
                new("SyntheticInstrument", $"synthetic-instrument:{accountIndex}"), channel, type.ToString(),
                "Synthetic", $"Synthetic {type}", null, null, null, null, null, channel, SyntheticDataset.Source, scenario);
            TransactionRiskSignal[] signals = scenario == "routine" ? [] : [new(Guid.NewGuid(), scenario, "High", reference, date)];
            var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(record)));
            using var activity = BankingEvents.Traces.StartActivity("Create synthetic transaction", ActivityKind.Internal);
            var transaction = BankingTransaction.Ingest(record, fingerprint, signals, [], [], date, id);
            // Capture the current trace for this event before the batch is saved.
            foreach (var domainEvent in transaction.DomainEvents)
                database.Enqueue(EventEnvelope.Create(domainEvent.EventId, BankingEvents.TransactionCreated,
                    JsonSerializer.Serialize(domainEvent, domainEvent.GetType()), domainEvent.OccurredAtUtc));
            transaction.ClearDomainEvents();
            database.Transactions.Add(transaction);
        }
    }
}
