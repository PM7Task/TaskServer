using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class SessionConfiguration : IEntityTypeConfiguration<StoredSession>
{
    public void Configure(EntityTypeBuilder<StoredSession> builder)
    {
        builder.ToTable("refresh_sessions", table => table.HasCheckConstraint("ck_refresh_sessions_expiry", "expires_at > created_at"));
        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(session => session.UserId).HasColumnName("user_id");
        builder.Property(session => session.MembershipId).HasColumnName("membership_id");
        builder.Property(session => session.MembershipVersion).HasColumnName("membership_version");
        builder.Property(session => session.CreatedAt).HasColumnName("created_at");
        builder.Property(session => session.ExpiresAt).HasColumnName("expires_at");
        builder.Property(session => session.RevokedAt).HasColumnName("revoked_at");
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(session => session.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(session => session.MembershipId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<StoredRefreshToken>
{
    public void Configure(EntityTypeBuilder<StoredRefreshToken> builder)
    {
        builder.ToTable("refresh_tokens");
        builder.HasKey(token => token.Hash);
        builder.Property(token => token.Hash).HasColumnName("hash").HasMaxLength(64);
        builder.Property(token => token.SessionId).HasColumnName("session_id");
        builder.Property(token => token.ConsumedAt).HasColumnName("consumed_at");
        builder.HasOne<StoredSession>().WithMany().HasForeignKey(token => token.SessionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(token => token.SessionId).IsUnique().HasFilter("consumed_at IS NULL");
    }
}

internal sealed class SecurityEventConfiguration : IEntityTypeConfiguration<StoredSecurityEvent>
{
    public void Configure(EntityTypeBuilder<StoredSecurityEvent> builder)
    {
        builder.ToTable("security_events");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.UserId).HasColumnName("user_id");
        builder.Property(row => row.SessionId).HasColumnName("session_id");
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ResourceId).HasColumnName("resource_id");
        builder.Property(row => row.Code).HasColumnName("code").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Succeeded).HasColumnName("succeeded");
        builder.Property(row => row.TraceId).HasColumnName("trace_id").HasMaxLength(32);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasIndex(row => row.OccurredAt);
        builder.HasIndex(row => new { row.OrganizationId, row.OccurredAt });
    }
}
