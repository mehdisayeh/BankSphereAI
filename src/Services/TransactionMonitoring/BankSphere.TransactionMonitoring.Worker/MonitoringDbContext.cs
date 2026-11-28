using BankSphere.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BankSphere.TransactionMonitoring.Worker;

public sealed class MonitoringDbContext(DbContextOptions<MonitoringDbContext> options) : OutboxDbContext(options)
{
    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseSqlServer(connection, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "monitoring"));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("monitoring");
        ConfigureOutbox(modelBuilder, "monitoring", transport: true, inbox: true);
    }
}

public sealed class MonitoringDesignFactory : IDesignTimeDbContextFactory<MonitoringDbContext>
{
    public MonitoringDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<MonitoringDbContext>();
        MonitoringDbContext.Configure(options, Environment.GetEnvironmentVariable("BANKSPHERE_SQL_CONNECTION")
            ?? @"Server=.\SQLEXPRESS;Database=BankSphere_Monitoring;Integrated Security=true;TrustServerCertificate=true");
        return new(options.Options);
    }
}
