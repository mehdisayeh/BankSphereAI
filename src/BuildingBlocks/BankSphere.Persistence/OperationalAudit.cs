using BankSphere.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace BankSphere.Persistence;

public static class OperationalAuditMapping
{
    public static void Configure(ModelBuilder modelBuilder, string schema)
    {
        modelBuilder.Entity<OperationalAuditEntry>(builder =>
        {
            builder.ToTable("OperationalAudit", schema);
            builder.HasKey(entry => entry.Id);
            builder.Property(entry => entry.ActorId).HasMaxLength(100);
            builder.Property(entry => entry.Action).HasMaxLength(200);
            builder.Property(entry => entry.Domain).HasMaxLength(40);
            builder.Property(entry => entry.EntityType).HasMaxLength(40);
            builder.Property(entry => entry.Outcome).HasMaxLength(20);
            builder.Property(entry => entry.CorrelationId).HasMaxLength(128);
            builder.Property(entry => entry.PreviousState).HasMaxLength(200);
            builder.Property(entry => entry.ResultingState).HasMaxLength(200);
            builder.HasIndex(entry => new { entry.EntityId, entry.OccurredAtUtc, entry.Id });
            builder.HasIndex(entry => new { entry.ActorId, entry.OccurredAtUtc });
            builder.HasIndex(entry => entry.CorrelationId);
        });
    }

    internal static OperationalAuditEntry Capture(EntityEntry<BankingAggregate> entry, OperationalAuditCommand command) =>
        new(Guid.NewGuid(), command.Actor, command.Domain, command.Action, command.EntityType, entry.Entity.Id,
            entry.Entity.UpdatedAtUtc, "succeeded", command.Correlation,
            entry.State == EntityState.Added ? null : State(entry, previous: true), State(entry, previous: false));

    private static string State(EntityEntry<BankingAggregate> entry, bool previous)
    {
        // Only project version and the aggregate's status enum. Contact, evidence and decision rationale stay in their owning model.
        var properties = previous ? entry.OriginalValues : entry.CurrentValues;
        var version = properties.GetValue<long>(nameof(BankingAggregate.Version));
        var status = entry.Metadata.FindProperty("Status")?.ClrType.IsEnum == true ? properties["Status"] : null;
        return FormattableString.Invariant($"Version {version}, status {status}");
    }
}
