using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class OrganizationCatalogConfiguration : IEntityTypeConfiguration<OrganizationCatalogEntry>
{
    public void Configure(EntityTypeBuilder<OrganizationCatalogEntry> builder)
    {
        builder.UseTpcMappingStrategy();
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.Name).HasColumnName("name").HasMaxLength(OrganizationCatalogEntry.MaxNameLength).IsRequired();
        builder.Property(row => row.Code).HasColumnName("code").HasMaxLength(OrganizationCatalogEntry.MaxCodeLength);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }

    public static void ConfigureTable<T>(EntityTypeBuilder<T> builder, string name) where T : OrganizationCatalogEntry
    {
        builder.ToTable(name, table =>
        {
            table.HasCheckConstraint($"ck_{name}_name", "length(btrim(name)) > 0");
            table.HasCheckConstraint($"ck_{name}_version", "version >= 1");
            table.HasCheckConstraint($"ck_{name}_timestamps", "updated_at >= created_at");
        });
    }
}
