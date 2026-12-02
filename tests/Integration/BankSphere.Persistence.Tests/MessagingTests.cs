using System.Diagnostics;
using BankSphere.Accounts.Infrastructure;
using BankSphere.Customers.Infrastructure;
using BankSphere.EventBus;
using BankSphere.FraudInvestigation.Application;
using BankSphere.FraudInvestigation.Infrastructure;
using BankSphere.Persistence;
using BankSphere.TransactionMonitoring.Worker;
using BankSphere.Transactions.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace BankSphere.Persistence.Tests;

[Collection("SQL Server")]
public sealed class MessagingTests
{
    [Fact]
    public async Task SeededTransactionsCreateFiveCasesAndCorrelatedEventsDespiteRedelivery()
    {
        await using var fixture = new SqlDatabase();
        await using var customers = fixture.Customers();
        await using var accounts = fixture.Accounts();
        await using var transactions = fixture.Transactions();
        await using var fraud = fixture.Fraud();
        await using var monitoring = new MonitoringDbContext(fixture.Options<MonitoringDbContext>("monitoring"));
        await customers.Database.MigrateAsync();
        await accounts.Database.MigrateAsync();
        await transactions.Database.MigrateAsync();
        await fraud.Database.MigrateAsync();
        await monitoring.Database.MigrateAsync();
        // Keep SQL Server's default large growth increments off this disposable test database.
        await transactions.Database.ExecuteSqlRawAsync("""
            DECLARE @database nvarchar(258) = QUOTENAME(DB_NAME());
            DECLARE @data nvarchar(258) = QUOTENAME((SELECT name FROM sys.database_files WHERE file_id = 1), '''');
            DECLARE @log nvarchar(258) = QUOTENAME((SELECT TOP (1) name FROM sys.database_files WHERE type = 1), '''');
            EXEC (N'ALTER DATABASE ' + @database + N' SET RECOVERY SIMPLE');
            EXEC (N'ALTER DATABASE ' + @database + N' MODIFY FILE (NAME = ' + @data + N', FILEGROWTH = 4MB)');
            EXEC (N'ALTER DATABASE ' + @database + N' MODIFY FILE (NAME = ' + @log + N', FILEGROWTH = 4MB)');
            """);

        using var source = new ActivityListener
        {
            ShouldListenTo = activitySource => activitySource.Name == BankingEvents.TelemetryName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData
        };
        ActivitySource.AddActivityListener(source);
        await CustomerSeed.LoadAsync(customers, default);
        await AccountSeed.LoadAsync(accounts, default);
        await TransactionSeed.LoadAsync(transactions, default);
        await CustomerSeed.LoadAsync(customers, default);
        await AccountSeed.LoadAsync(accounts, default);
        await TransactionSeed.LoadAsync(transactions, default);
        Assert.Equal(100, await customers.Customers.CountAsync());
        Assert.Equal(150, await accounts.Accounts.CountAsync());
        Assert.Equal(2000, await transactions.Transactions.CountAsync());
        Assert.Equal(2000, await transactions.Set<OutboxMessage>().CountAsync());
        var sampledTransaction = SyntheticDataset.TransactionId(1999);
        var comparisonHistory = await new FraudTransactionHistoryReader(transactions).GetAsync(sampledTransaction, default);
        Assert.NotNull(comparisonHistory);
        Assert.Equal(sampledTransaction, comparisonHistory.TransactionId);
        Assert.NotEmpty(comparisonHistory.Items);
        Assert.All(comparisonHistory.Items, item => Assert.NotEqual(sampledTransaction, item.Id));
        var transactionRows = await transactions.Set<OutboxMessage>().AsNoTracking().ToListAsync();
        var cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        var rules = new MonitoringRules(cache, NullLogger<MonitoringRules>.Instance);
        foreach (var input in transactionRows.Where(row =>
                     Read(row).Read<TransactionCreatedData>().SimulationScenarioId != "routine"))
        {
            var message = Read(input);
            using var activity = message.StartActivity("Monitor transaction", ActivityKind.Consumer);
            await new MonitorTransactions(monitoring, rules, TimeProvider.System).HandleAsync(message, default);

            await using var duplicate = new MonitoringDbContext(fixture.Options<MonitoringDbContext>("monitoring"));
            await new MonitorTransactions(duplicate, rules, TimeProvider.System).HandleAsync(message, default);
        }
        var routine = transactionRows.First(row => Read(row).Read<TransactionCreatedData>().SimulationScenarioId == "routine");
        await new MonitorTransactions(monitoring, rules, TimeProvider.System).HandleAsync(Read(routine), default);
        var alerts = await monitoring.Set<OutboxMessage>().AsNoTracking().ToListAsync();
        Assert.Equal(5, alerts.Count);
        Assert.Equal(6, await monitoring.Set<InboxMessage>().CountAsync());

        foreach (var alert in alerts)
        {
            var parent = Assert.Single(transactionRows, row => row.Id == alert.CausationId);
            Assert.Equal(parent.CorrelationId, alert.CorrelationId);
            var message = Read(alert);
            using var activity = message.StartActivity("Open fraud case", ActivityKind.Consumer);
            await using var duplicate = fixture.Fraud();
            await Task.WhenAll(new OpenMonitoredCase(fraud, TimeProvider.System).HandleAsync(message, default),
                new OpenMonitoredCase(duplicate, TimeProvider.System).HandleAsync(message, default));
        }
        Assert.Equal(5, await fraud.Cases.CountAsync());
        Assert.Equal(5, await fraud.Cases.SelectMany(item => item.Indicators).CountAsync());
        Assert.Equal(5, await fraud.Set<InboxMessage>().CountAsync());
        var created = await fraud.Set<OutboxMessage>().Where(row => row.Type == BankingEvents.FraudInvestigationCreated).ToListAsync();
        Assert.Equal(5, created.Count);
        var cases = created.Select(row => Read(row).Read<FraudInvestigationCreated>()).ToArray();
        var grantCatalog = await DevelopmentCatalog.CasesOnSeededParents(fraud).ToArrayAsync();
        Assert.Equal(cases.Length, grantCatalog.Length);
        foreach (var item in cases)
        {
            var candidate = Assert.Single(grantCatalog, row => row.Id == item.CaseId);
            Assert.Equal(item.TransactionId, candidate.TransactionId);
            var anchor = await transactions.Transactions.SingleAsync(row => row.Id == candidate.TransactionId);
            Assert.True(anchor.IsSynthetic);
            Assert.Equal(anchor.CustomerId, candidate.CustomerId);
            Assert.Equal(anchor.AccountId, candidate.AccountId);
        }
        var directory = new ListFraudInvestigationsHandler(new FraudCaseRepository(fraud));
        var approvedIds = cases.Take(2).Select(item => item.CaseId).ToArray();
        var visible = await directory.Handle(new(DetectionSource: "TransactionMonitoring"), approvedIds, null, default);
        Assert.Equal(2, visible.TotalCount);
        Assert.All(visible.Items, item => Assert.Contains(item.Id, approvedIds));
        var scoped = await directory.Handle(new(), approvedIds, cases[0].TransactionId, default);
        Assert.Equal(cases[0].CaseId, Assert.Single(scoped.Items).Id);
        foreach (var unapproved in cases.Skip(2))
        {
            Assert.Equal(0, (await directory.Handle(new(Search: unapproved.CaseId.ToString()), approvedIds, null, default)).TotalCount);
            Assert.Equal(0, (await directory.Handle(new(), approvedIds, unapproved.TransactionId, default)).TotalCount);
        }
        Assert.Equal(0, (await directory.Handle(new(), [], null, default)).TotalCount);

        foreach (var row in created.Concat(alerts).Concat(created).Concat(alerts))
        {
            await using var projection = fixture.Transactions();
            await new MonitoringProjection(projection).HandleAsync(Read(row), default);
        }
        Assert.Equal(5, await transactions.Alerts.CountAsync());
        Assert.Equal(5, await transactions.MonitoringCases.CountAsync());
        var projected = await transactions.MonitoringCases.Join(transactions.Alerts,
            link => new { link.AlertId, link.TransactionId }, alert => new { AlertId = alert.Id, alert.TransactionId },
            (link, alert) => new { link.Severity, alert.Rule }).ToListAsync();
        Assert.Equal(5, projected.Count);
        Assert.All(projected, item => Assert.Equal("High", item.Severity));

        foreach (var message in created)
        {
            var parent = Assert.Single(alerts, row => row.Id == message.CausationId);
            Assert.Equal(parent.CorrelationId, message.CorrelationId);
            Assert.True(ActivityContext.TryParse(message.TraceParent, message.TraceState, out var trace));
            Assert.Equal(message.CorrelationId, trace.TraceId.ToString());
        }
    }

    private static EventEnvelope Read(OutboxMessage row) =>
        new(row.Id, row.Type, row.Payload, row.OccurredAtUtc, row.CorrelationId!, row.CausationId, row.TraceParent, row.TraceState);
}
