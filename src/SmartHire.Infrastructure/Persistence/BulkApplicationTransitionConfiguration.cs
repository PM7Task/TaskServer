using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredBulkApplicationTransition(Guid OrganizationId, Guid UserId, Guid Key, Guid MembershipId, string RequestHash,
    string Receipt, DateTimeOffset ExpiresAt);

internal sealed class BulkApplicationTransitionConfiguration : IEntityTypeConfiguration<StoredBulkApplicationTransition>
{
    public void Configure(EntityTypeBuilder<StoredBulkApplicationTransition> builder)
    {
        builder.ToTable("bulk_application_transitions");
        builder.HasKey(row => new { row.OrganizationId, row.UserId, row.Key });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.UserId).HasColumnName("user_id");
        builder.Property(row => row.Key).HasColumnName("idempotency_key");
        builder.Property(row => row.MembershipId).HasColumnName("membership_id");
        builder.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        builder.Property(row => row.Receipt).HasColumnName("receipt").HasColumnType("jsonb");
        builder.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.ExpiresAt });
    }
}
