using System.Text.Json;
using BankSphere.EventBus;
using BankSphere.SharedKernel;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BankSphere.Persistence;

public abstract class OutboxDbContext(DbContextOptions options) : DbContext(options), IOperationalAuditStore
{
    protected static void ConfigureOutbox(ModelBuilder modelBuilder, string schema, bool transport = false, bool inbox = false)
    {
        modelBuilder.Entity<OutboxMessage>(builder =>
        {
            builder.ToTable("OutboxMessages", schema);
            builder.HasKey(message => message.Id);
            builder.Property(message => message.Type).HasMaxLength(250).IsRequired();
            builder.Property(message => message.Payload).IsRequired();
            builder.HasIndex(message => new { message.PublishedAtUtc, message.OccurredAtUtc });
            if (transport)
            {
                builder.Property(message => message.CorrelationId).HasMaxLength(128);
                builder.Property(message => message.TraceParent).HasMaxLength(128);
                builder.Property(message => message.TraceState).HasMaxLength(512);
            }
            else
            {
                builder.Ignore(message => message.CorrelationId);
                builder.Ignore(message => message.CausationId);
                builder.Ignore(message => message.TraceParent);
                builder.Ignore(message => message.TraceState);
            }
        });
        if (inbox)
        {
            modelBuilder.Entity<InboxMessage>().ToTable("InboxMessages", schema).HasKey(message => message.Id);
        }
    }

    private OperationalAuditCommand? auditCommand;

    public void SetAuditCommand(OperationalAuditCommand command) => auditCommand = command;

    public async Task<OperationalAuditPage> ReadAuditAsync(IReadOnlyCollection<Guid> ids, OperationalAuditQuery filter, CancellationToken token)
    {
        var query = Set<OperationalAuditEntry>().AsNoTracking().Where(item => ids.Contains(item.EntityId));
        if (filter.Actor is not null) query = query.Where(item => item.ActorId == filter.Actor);
        if (filter.Entity.HasValue) query = query.Where(item => item.EntityId == filter.Entity.Value);
        if (filter.Action is not null) query = query.Where(item => item.Action == filter.Action);
        if (filter.From.HasValue) query = query.Where(item => item.OccurredAtUtc >= filter.From.Value);
        if (filter.To.HasValue) query = query.Where(item => item.OccurredAtUtc <= filter.To.Value);
        if (filter.Outcome is not null) query = query.Where(item => item.Outcome == filter.Outcome);
        if (filter.Correlation is not null) query = query.Where(item => item.CorrelationId == filter.Correlation);
        var rows = await query.OrderByDescending(item => item.OccurredAtUtc).ThenBy(item => item.Id)
            .Skip(filter.Offset).Take(filter.Limit + 1).ToArrayAsync(token);
        return new(rows.Take(filter.Limit).ToArray(), rows.Length > filter.Limit ? filter.Offset + filter.Limit : null);
    }

    public EventEnvelope? IncomingEvent { get; internal set; }

    public void Enqueue(EventEnvelope message) => Set<OutboxMessage>().Add(new()
    {
        Id = message.Id, Type = message.Type, Payload = message.Payload, OccurredAtUtc = message.OccurredAtUtc,
        CorrelationId = message.CorrelationId, CausationId = message.CausationId,
        TraceParent = message.TraceParent, TraceState = message.TraceState
    });

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var entries = ChangeTracker.Entries<BankingAggregate>().ToArray();
        if (auditCommand is { } command)
        {
            foreach (var entry in entries.Where(item => item.State == EntityState.Added ||
                item.State == EntityState.Modified && item.Property(nameof(BankingAggregate.Version)).IsModified))
                Set<OperationalAuditEntry>().Add(OperationalAuditMapping.Capture(entry, command));
        }
        var roots = entries.Select(entry => entry.Entity).ToArray();
        var events = roots.SelectMany(root => root.DomainEvents).ToArray();
        foreach (var domainEvent in events)
        {
            Enqueue(EventEnvelope.Create(domainEvent.EventId, domainEvent.GetType().Name + ".v1",
                JsonSerializer.Serialize(domainEvent, domainEvent.GetType()), domainEvent.OccurredAtUtc, IncomingEvent));
        }
        try
        {
            // One relational SaveChanges transaction persists aggregate + owned history + outbox.
            var result = await base.SaveChangesAsync(cancellationToken);
            foreach (var root in roots) root.ClearDomainEvents();
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new BusinessException("persistence.concurrency", "The resource changed; reload and retry.", FailureKind.Conflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            throw new BusinessException("persistence.duplicate", "A conflicting business identifier or active investigation already exists.", FailureKind.Conflict);
        }
    }
}
