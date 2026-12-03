using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

public sealed class SmartHireDbContext(DbContextOptions<SmartHireDbContext> options)
    : IdentityDbContext<SmartHireUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<StoredSession> RefreshSessions => Set<StoredSession>();
    public DbSet<StoredRefreshToken> RefreshTokens => Set<StoredRefreshToken>();
    public DbSet<StoredSecurityEvent> SecurityEvents => Set<StoredSecurityEvent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        ConfigureOrganizations(builder);
        ConfigureMemberships(builder);
        builder.ApplyConfiguration(new SessionConfiguration());
        builder.ApplyConfiguration(new RefreshTokenConfiguration());
        builder.ApplyConfiguration(new SecurityEventConfiguration());

        var user = builder.Entity<SmartHireUser>();
        user.Property(account => account.Email).IsRequired();
        user.Property(account => account.NormalizedEmail).IsRequired();
        user.HasIndex(account => account.NormalizedEmail).IsUnique();
        user.Property(account => account.DisplayName).HasMaxLength(SmartHireUser.MaxDisplayNameLength).IsRequired();
    }

    private static void ConfigureOrganizations(ModelBuilder modelBuilder)
    {
        var builder = modelBuilder.Entity<Organization>();
        builder.ToTable("organizations", table =>
        {
            table.HasCheckConstraint("ck_organizations_name", "length(btrim(name)) > 0");
            table.HasCheckConstraint("ck_organizations_version", "version >= 1");
            table.HasCheckConstraint("ck_organizations_timestamps", "updated_at >= created_at");
        });
        builder.HasKey(organization => organization.Id);
        builder.Property(organization => organization.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(organization => organization.Name).HasColumnName("name").HasMaxLength(Organization.MaxNameLength).IsRequired();
        builder.Property(organization => organization.CreatedAt).HasColumnName("created_at");
        builder.Property(organization => organization.UpdatedAt).HasColumnName("updated_at");
        builder.Property(organization => organization.Version).HasColumnName("version").IsConcurrencyToken();
    }

    private static void ConfigureMemberships(ModelBuilder modelBuilder)
    {
        var builder = modelBuilder.Entity<Membership>();
        builder.ToTable("memberships", table => table.HasCheckConstraint(
            "ck_memberships_staff_role", "role IN ('Hr', 'HiringManager', 'Interviewer', 'Admin')"));
        builder.HasKey(membership => membership.Id);
        builder.Property(membership => membership.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(membership => membership.OrganizationId).HasColumnName("organization_id");
        builder.Property(membership => membership.UserId).HasColumnName("user_id");
        builder.Property(membership => membership.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(32);
        builder.HasIndex(membership => new { membership.OrganizationId, membership.UserId, membership.Role }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(membership => membership.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(membership => membership.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
