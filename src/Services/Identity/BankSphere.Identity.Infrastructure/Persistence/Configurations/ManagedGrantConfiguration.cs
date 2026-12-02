using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BankSphere.Identity.Infrastructure;

public sealed class ManagedGrantConfiguration : IEntityTypeConfiguration<ManagedGrant>
{
    public void Configure(EntityTypeBuilder<ManagedGrant> builder)
    {
        builder.ToTable("ManagedResourceGrants");
        builder.HasKey(grant => new { grant.UserId, grant.Resource, grant.ResourceId, grant.Write });
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(grant => grant.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
