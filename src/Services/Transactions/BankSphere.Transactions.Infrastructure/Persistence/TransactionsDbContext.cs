using BankSphere.Transactions.Domain;
using BankSphere.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Transactions.Infrastructure;

public sealed class TransactionsDbContext(DbContextOptions<TransactionsDbContext> options) : OutboxDbContext(options)
{
    public DbSet<BankingTransaction> Transactions => Set<BankingTransaction>();
    public DbSet<MonitoringAlert> Alerts => Set<MonitoringAlert>();
    public DbSet<MonitoringCaseLink> MonitoringCases => Set<MonitoringCaseLink>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("transactions");
        ConfigureOutbox(modelBuilder, "transactions", transport: true, inbox: true);
        OperationalAuditMapping.Configure(modelBuilder, "transactions");
        var alerts = modelBuilder.Entity<MonitoringAlert>();
        alerts.Property(row => row.Rule).HasMaxLength(100);
        alerts.HasIndex(row => new { row.TransactionId, row.DetectedAtUtc, row.Id });
        alerts.HasIndex(row => new { row.DetectedAtUtc, row.Id });
        var cases = modelBuilder.Entity<MonitoringCaseLink>();
        cases.HasKey(row => row.CaseId);
        cases.Property(row => row.RiskLevel).HasMaxLength(100);
        cases.Property(row => row.Severity).HasMaxLength(100);
        cases.HasIndex(row => new { row.AlertId, row.TransactionId });
        modelBuilder.ApplyConfiguration(new BankingTransactionConfiguration());
        BankingMapping.Conventions(modelBuilder);
    }
}
