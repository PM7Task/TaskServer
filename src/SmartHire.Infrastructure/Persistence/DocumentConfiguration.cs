using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Onboarding;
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
            table.HasCheckConstraint("ck_documents_purpose", """
                (purpose = 'Resume' AND organization_id IS NULL AND onboarding_id IS NULL)
                OR (purpose = 'Onboarding' AND organization_id IS NOT NULL AND onboarding_id IS NOT NULL)
                """);
            table.HasCheckConstraint("ck_documents_scan_status", "scan_status IN ('Pending', 'Clean', 'Infected')");
            table.HasCheckConstraint("ck_documents_scan_attempt", "scan_attempted_at IS NULL OR scan_attempted_at >= created_at");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OwnerId).HasColumnName("owner_id");
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.OnboardingId).HasColumnName("onboarding_id");
        builder.Property(row => row.StorageKey).HasColumnName("storage_key");
        builder.Property(row => row.FileName).HasColumnName("file_name").HasMaxLength(255);
        builder.Property(row => row.MediaType).HasColumnName("media_type").HasMaxLength(100);
        builder.Property(row => row.Sha256).HasColumnName("sha256").HasMaxLength(64);
        builder.Property(row => row.Size).HasColumnName("size");
        builder.Property(row => row.Purpose).HasColumnName("purpose").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.ScanStatus).HasColumnName("scan_status").HasConversion<string>().HasMaxLength(32).IsConcurrencyToken();
        builder.Property(row => row.ScanAttemptedAt).HasColumnName("scan_attempted_at").IsConcurrencyToken();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.HasIndex(row => row.StorageKey).IsUnique();
        builder.HasIndex(row => new { row.OwnerId, row.Purpose, row.CreatedAt });
        builder.HasIndex(row => new { row.ScanAttemptedAt, row.CreatedAt }).HasFilter("scan_status = 'Pending'");
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Onboarding>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OnboardingId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class DocumentEventConfiguration : IEntityTypeConfiguration<StoredDocumentEvent>
{
    public void Configure(EntityTypeBuilder<StoredDocumentEvent> builder)
    {
        builder.ToTable("document_events");
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.DocumentId).HasColumnName("document_id");
        builder.Property(row => row.ActorId).HasColumnName("actor_id");
        builder.Property(row => row.SessionId).HasColumnName("session_id");
        builder.Property(row => row.Code).HasColumnName("code").HasMaxLength(64);
        builder.Property(row => row.TraceId).HasColumnName("trace_id").HasMaxLength(32);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasIndex(row => row.DocumentId);
    }
}

internal sealed class DocumentDeletionConfiguration : IEntityTypeConfiguration<StoredDocumentDeletion>
{
    public void Configure(EntityTypeBuilder<StoredDocumentDeletion> builder)
    {
        builder.ToTable("document_deletions");
        builder.HasKey(row => row.DocumentId);
        builder.Property(row => row.DocumentId).HasColumnName("document_id").ValueGeneratedNever();
        builder.Property(row => row.StorageKey).HasColumnName("storage_key");
        builder.Property(row => row.NextAttemptAt).HasColumnName("next_attempt_at").IsConcurrencyToken();
        builder.HasIndex(row => row.NextAttemptAt);
    }
}
