using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Communications;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal static class MessageTemplateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var template = model.Entity<MessageTemplate>();
        template.ToTable("message_templates", table => table.HasCheckConstraint("ck_message_template_version", "version >= 1"));
        template.HasKey(row => row.Id);
        template.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        template.Property(row => row.OrganizationId).HasColumnName("organization_id");
        template.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        template.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        template.Property(row => row.ArchivedAt).HasColumnName("archived_at");
        template.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        template.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id }).HasFilter("archived_at IS NULL");

        var revision = model.Entity<MessageTemplateVersion>();
        revision.ToTable("message_template_versions", table => table.HasCheckConstraint("ck_message_template_content",
            "version >= 1 AND btrim(name) <> '' AND btrim(subject) <> '' AND btrim(body) <> ''"));
        revision.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.Version).HasColumnName("version");
        revision.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        revision.Property(row => row.Subject).HasColumnName("subject").HasMaxLength(250);
        revision.Property(row => row.Body).HasColumnName("body").HasMaxLength(8000);
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.HasOne<MessageTemplate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
