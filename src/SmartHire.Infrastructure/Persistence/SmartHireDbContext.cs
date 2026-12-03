using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

public sealed class SmartHireDbContext(DbContextOptions<SmartHireDbContext> options) : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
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
}
