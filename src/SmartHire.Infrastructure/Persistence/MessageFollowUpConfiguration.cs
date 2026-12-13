using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Communications;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class MessageFollowUpConfiguration : IEntityTypeConfiguration<StoredMessageFollowUp>
{
    public void Configure(EntityTypeBuilder<StoredMessageFollowUp> builder)
    {
        builder.ToTable("message_follow_ups", table => table.HasCheckConstraint("ck_message_follow_up_state",
            "version >= 1 AND (completed_at IS NULL OR completed_at = updated_at)"));
        builder.HasKey(row => row.MessageId);
        builder.Property(row => row.MessageId).HasColumnName("message_id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.CreatedByMembershipId).HasColumnName("created_by_membership_id");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.DueAt).HasColumnName("due_at");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at");
        builder.HasOne<StoredApplicationMessage>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MessageId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.CreatedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.DueAt }).HasFilter("completed_at IS NULL");
    }
}

internal sealed class MessageFollowUpEventConfiguration : IEntityTypeConfiguration<StoredMessageFollowUpEvent>
{
    public void Configure(EntityTypeBuilder<StoredMessageFollowUpEvent> builder)
    {
        builder.ToTable("message_follow_up_events", table => table.HasCheckConstraint("ck_message_follow_up_event_version",
            "version >= 1 AND (NOT completed OR version >= 2)"));
        builder.HasKey(row => new { row.OrganizationId, row.MessageId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.MessageId).HasColumnName("message_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.Property(row => row.Completed).HasColumnName("completed");
        builder.HasOne<StoredMessageFollowUp>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MessageId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.MessageId }).OnDelete(DeleteBehavior.Restrict);
    }
}
