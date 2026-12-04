using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BankSphere.Persistence;

public static partial class DatabaseStartup
{
    public static async Task InitializeDatabaseAsync<TContext>(this IHost host,
        Func<TContext, CancellationToken, Task>? seed = null) where TContext : DbContext
    {
        var configuration = host.Services.GetRequiredService<IConfiguration>();
        var logger = host.Services.GetRequiredService<ILogger<TContext>>();
        if (!configuration.GetValue<bool>("Database:MigrateOnStartup"))
        {
            LogStartupDisabled(logger, typeof(TContext).Name);
            return;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        await using var scope = host.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TContext>();
        var connection = database.Database.GetDbConnection();
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["Database"] = connection.Database,
            ["DataSource"] = connection.DataSource
        });

        var phase = "migrations";
        try
        {
            LogMigrationsStarting(logger, connection.Database);
            await database.Database.MigrateAsync(timeout.Token);
            LogMigrationsComplete(logger, connection.Database);

            if (seed is not null && configuration.GetValue<bool>("Database:SeedSynthetic")
                && host.Services.GetRequiredService<IHostEnvironment>().IsDevelopment())
            {
                phase = "development seeding";
                LogSeedStarting(logger, SyntheticDataset.Source, connection.Database);
                await seed(database, timeout.Token);
                LogSeedComplete(logger, SyntheticDataset.Source, connection.Database);
            }
        }
        catch (Exception exception)
        {
            LogStartupFailed(logger, phase, connection.Database, exception);
            throw;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database startup disabled for {Context}")]
    private static partial void LogStartupDisabled(ILogger logger, string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying EF Core migrations to {Database}")]
    private static partial void LogMigrationsStarting(ILogger logger, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "EF Core migrations complete for {Database}")]
    private static partial void LogMigrationsComplete(ILogger logger, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "Loading synthetic dataset {Dataset} into {Database}")]
    private static partial void LogSeedStarting(ILogger logger, string dataset, string database);

    [LoggerMessage(Level = LogLevel.Information, Message = "Synthetic dataset {Dataset} ready in {Database}")]
    private static partial void LogSeedComplete(ILogger logger, string dataset, string database);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Database startup failed during {Phase} for {Database}")]
    private static partial void LogStartupFailed(ILogger logger, string phase, string database, Exception exception);

    public static async Task SeedBatchAsync(this DbContext database, Func<CancellationToken, Task> seed,
        CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        await database.AcquireLockAsync("banksphere-synthetic-seed-v1", cancellationToken);
        await seed(cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        database.ChangeTracker.Clear();
    }
}

public static class SyntheticDataset
{
    public const string Source = "banksphere-development-seed-v1";
    public const int CustomerCount = 100;
    public const int DemoCustomerCount = 24;
    public const int AccountCount = 150;
    public const int TransactionCount = 2000;
    public const int DemoActivityCount = 240;
    public static readonly DateTimeOffset Epoch = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static DateOnly? DemoActivityDate(IHostEnvironment environment, IConfiguration configuration) =>
        environment.IsDevelopment() && DateOnly.TryParseExact(configuration["Database:DemoActivityDate"],
            "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date > DateOnly.FromDateTime(Epoch.UtcDateTime).AddDays(28)
        && date <= DateOnly.FromDateTime(DateTime.UtcNow) ? date : null;

    public static Guid CustomerId(int index) => Id("customer", index);
    public static Guid AccountId(int index) => Id("account", index);
    public static Guid TransactionId(int index) => Id("transaction", index);
    public static Guid DemoActivityId(int index) => Id("dashboard-activity", index);
    public static Guid CreditApplicationId(int index) => Id("credit-application", index);
    public static Guid ComplianceCaseId(int index) => Id("compliance-case", index);
    public static int AccountOwner(int accountIndex) => accountIndex % CustomerCount;

    private static Guid Id(string entity, int index)
    {
        var key = string.Create(CultureInfo.InvariantCulture, $"{Source}:{entity}:{index}");
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }
}
