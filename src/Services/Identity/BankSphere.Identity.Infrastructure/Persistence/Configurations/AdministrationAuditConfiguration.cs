using BankSphere.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankSphere.Identity.Infrastructure;

public sealed class AdministrationAuditConfiguration : IEntityTypeConfiguration<AdministrationAudit>
{
    public void Configure(EntityTypeBuilder<AdministrationAudit> builder)
    {
        builder.ToTable("AdministrationAudits");
        builder.HasKey(value => value.Id);
        builder.Property(value => value.Action).HasMaxLength(80);
        builder.Property(value => value.Outcome).HasMaxLength(20);
        builder.Property(value => value.CorrelationId).HasMaxLength(128);
        builder.Property(value => value.PreviousState).HasMaxLength(200);
        builder.Property(value => value.ResultingState).HasMaxLength(200);
        builder.HasIndex(value => new { value.OccurredAtUtc, value.Id });
        builder.HasIndex(value => new { value.EntityId, value.OccurredAtUtc });
        builder.HasIndex(value => new { value.ActorId, value.OccurredAtUtc });
        builder.HasIndex(value => value.CorrelationId);
    }
}
