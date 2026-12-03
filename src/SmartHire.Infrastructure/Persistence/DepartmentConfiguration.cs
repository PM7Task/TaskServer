using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class DepartmentConfiguration : IEntityTypeConfiguration<Department>
{
    public void Configure(EntityTypeBuilder<Department> builder)
    {
        builder.ToTable("departments", table =>
        {
            table.HasCheckConstraint("ck_departments_parent_not_self", "parent_id <> id");
            table.HasCheckConstraint("ck_departments_name", "length(btrim(name)) > 0");
            table.HasCheckConstraint("ck_departments_version", "version >= 1");
            table.HasCheckConstraint("ck_departments_timestamps", "updated_at >= created_at");
        });
        builder.HasKey(row => row.Id);
        builder.HasAlternateKey(row => new { row.OrganizationId, row.Id });
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ParentId).HasColumnName("parent_id");
        builder.Property(row => row.Name).HasColumnName("name").HasMaxLength(Department.MaxNameLength).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ParentId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
