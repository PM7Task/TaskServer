using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Infrastructure.Documents;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class DocumentConfiguration : IEntityTypeConfiguration<StoredDocument>
{
    public void Configure(EntityTypeBuilder<StoredDocument> builder)
    {
        builder.ToTable("documents", table =>
        {
            table.HasCheckConstraint("ck_documents_size", "size BETWEEN 1 AND 10485760");
            table.HasCheckConstraint("ck_documents_purpose", "purpose = 'Resume'");
            table.HasCheckConstraint("ck_documents_scan_status", "scan_status = 'Pending'");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OwnerId).HasColumnName("owner_id");
        builder.Property(row => row.StorageKey).HasColumnName("storage_key");
        builder.Property(row => row.FileName).HasColumnName("file_name").HasMaxLength(255);
        builder.Property(row => row.MediaType).HasColumnName("media_type").HasMaxLength(100);
        builder.Property(row => row.Sha256).HasColumnName("sha256").HasMaxLength(64);
        builder.Property(row => row.Size).HasColumnName("size");
        builder.Property(row => row.Purpose).HasColumnName("purpose").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.ScanStatus).HasColumnName("scan_status").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(row => row.StorageKey).IsUnique();
        builder.HasIndex(row => new { row.OwnerId, row.Purpose, row.CreatedAt });
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.OwnerId).OnDelete(DeleteBehavior.Restrict);
    }
}
