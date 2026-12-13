using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Infrastructure.Communications;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class MessageEmailConfiguration : IEntityTypeConfiguration<StoredMessageEmail>
{
    public void Configure(EntityTypeBuilder<StoredMessageEmail> builder)
    {
        builder.ToTable("message_email_deliveries", table => table.HasCheckConstraint("ck_message_email_state",
            "attempts BETWEEN 0 AND 5 AND ((status = 'Sent' AND sent_at IS NOT NULL) OR (status IN ('Pending', 'Failed') AND sent_at IS NULL))"));
        builder.HasKey(row => row.MessageId);
        builder.Property(row => row.MessageId).HasColumnName("message_id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsConcurrencyToken();
        builder.Property(row => row.NextAttemptAt).HasColumnName("next_attempt_at").IsConcurrencyToken();
        builder.Property(row => row.Attempts).HasColumnName("attempts").IsConcurrencyToken();
        builder.Property(row => row.SentAt).HasColumnName("sent_at");
        builder.HasOne<StoredApplicationMessage>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MessageId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.NextAttemptAt, row.MessageId }).HasFilter("status = 'Pending'");
    }
}
