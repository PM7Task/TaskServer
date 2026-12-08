using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal static class OfferTemplateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var template = model.Entity<OfferTemplate>();
        template.ToTable("offer_templates", table => table.HasCheckConstraint("ck_offer_template_version", "version >= 1"));
        template.HasKey(row => row.Id);
        template.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        template.Property(row => row.OrganizationId).HasColumnName("organization_id");
        template.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        template.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        template.Property(row => row.ArchivedAt).HasColumnName("archived_at");
        template.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        template.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id }).HasFilter("archived_at IS NULL");

        var revision = model.Entity<OfferTemplateVersion>();
        revision.ToTable("offer_template_versions", table => table.HasCheckConstraint("ck_offer_template_revision",
            "version >= 1 AND btrim(name) <> '' AND btrim(conditions) <> '' AND compensation_minor > 0 AND currency ~ '^[A-Z]{3}$'"));
        revision.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.Version).HasColumnName("version");
        revision.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        revision.Property(row => row.CompensationMinor).HasColumnName("compensation_minor");
        revision.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3);
        revision.Property(row => row.Conditions).HasColumnName("conditions").HasMaxLength(8000);
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.HasOne<OfferTemplate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
