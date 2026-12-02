using System.Data;
using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BankSphere.Persistence;

public static class MutationOutcomeMapping
{
    public static void Configure(ModelBuilder modelBuilder, string schema)
    {
        modelBuilder.Entity<MutationOutcome>(builder =>
        {
            builder.ToTable("MutationOutcomes", schema);
            builder.HasKey(value => value.Scope);
            builder.Property(value => value.Scope).HasColumnType("char(64)");
            builder.Property(value => value.Fingerprint).HasColumnType("char(64)");
            builder.Property(value => value.Location).HasMaxLength(512);
            builder.Property(value => value.ContentType).HasMaxLength(128);
            builder.HasIndex(value => value.ExpiresAtUtc);
        });
    }
}

public sealed class SqlMutationOutcomeStore<TDatabase>(TDatabase database) : IMutationOutcomeStore
    where TDatabase : OutboxDbContext
{
    public async Task<IMutationOutcomeTransaction> BeginAsync(string scope, CancellationToken cancellationToken)
    {
        var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            Guard.Against(!await TryLockAsync(database, scope, cancellationToken),
                "idempotency.in_progress", "The operation is in progress. Reconcile later.", FailureKind.Conflict);
            var prior = await database.Set<MutationOutcome>().AsNoTracking()
                .SingleOrDefaultAsync(value => value.Scope == scope, cancellationToken);
            return new OutcomeTransaction(database, transaction, scope, prior);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task DeleteExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var expired = database.Set<MutationOutcome>().Where(value => value.ExpiresAtUtc <= cutoff);
        var batch = expired.OrderBy(value => value.ExpiresAtUtc).ThenBy(value => value.Scope).Select(value => value.Scope).Take(1000);
        await expired.Where(value => batch.Contains(value.Scope)).ExecuteDeleteAsync(cancellationToken);
    }

    private static async Task<bool> TryLockAsync(DbContext database, string scope, CancellationToken cancellationToken)
    {
        // A SQL Server transaction-owned lock serializes matching requests across service instances.
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.Transaction = database.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = @scope, @LockMode = 'Exclusive',
                @LockOwner = 'Transaction', @LockTimeout = 10000;
            SELECT @result;
            """;
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@scope";
        parameter.DbType = DbType.String;
        parameter.Value = scope;
        command.Parameters.Add(parameter);
        return (int)(await command.ExecuteScalarAsync(cancellationToken))! >= 0;
    }

    private sealed class OutcomeTransaction(OutboxDbContext database, IDbContextTransaction transaction,
        string scope, MutationOutcome? prior) : IMutationOutcomeTransaction
    {
        public MutationOutcome? Prior => prior;

        public async Task CommitAsync(MutationOutcome outcome, CancellationToken cancellationToken)
        {
            if (outcome.Scope != scope)
                throw new InvalidOperationException("The mutation outcome must match the locked scope.");

            var outcomes = database.Set<MutationOutcome>();
            if (prior is not null)
                await outcomes.Where(value => value.Scope == scope).ExecuteDeleteAsync(cancellationToken);
            outcomes.Add(outcome);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
