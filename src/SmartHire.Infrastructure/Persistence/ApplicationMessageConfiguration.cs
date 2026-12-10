using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Communications;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Communications;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class ApplicationMessageConfiguration : IEntityTypeConfiguration<StoredApplicationMessage>
{
    public void Configure(EntityTypeBuilder<StoredApplicationMessage> builder)
    {
        builder.ToTable("application_messages", table =>
        {
            table.HasCheckConstraint("ck_application_messages_direction",
                "(direction = 'ToCandidate' AND sender_membership_id IS NOT NULL) OR (direction = 'ToRecruiter' AND sender_membership_id IS NULL)");
            table.HasCheckConstraint("ck_application_messages_text", "btrim(subject) <> '' AND btrim(body) <> ''");
            table.HasCheckConstraint("ck_application_messages_template",
                "num_nonnulls(template_id, template_version) IN (0, 2) AND (template_id IS NULL OR (reply_to_id IS NULL AND direction = 'ToCandidate'))");
            table.HasCheckConstraint("ck_application_messages_reply", "direction <> 'ToRecruiter' OR reply_to_id IS NOT NULL");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ApplicationId).HasColumnName("application_id");
        builder.Property(row => row.CandidateUserId).HasColumnName("candidate_user_id");
        builder.Property(row => row.SenderMembershipId).HasColumnName("sender_membership_id");
        builder.Property(row => row.ReplyToId).HasColumnName("reply_to_id");
        builder.Property(row => row.TemplateId).HasColumnName("template_id");
        builder.Property(row => row.TemplateVersion).HasColumnName("template_version");
        builder.Property(row => row.Direction).HasColumnName("direction").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.Subject).HasColumnName("subject").HasMaxLength(250);
        builder.Property(row => row.Body).HasColumnName("body").HasMaxLength(8000);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.CandidateUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.SenderMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MessageTemplateVersion>().WithMany()
            .HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.TemplateVersion }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredApplicationMessage>().WithMany()
            .HasForeignKey(row => new { row.OrganizationId, row.ApplicationId, row.CandidateUserId, row.ReplyToId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.ApplicationId, row.CandidateUserId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.ApplicationId, row.CreatedAt });
        builder.HasIndex(row => new { row.CandidateUserId, row.CreatedAt });
    }
}
