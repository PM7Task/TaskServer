using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Onboarding;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Onboardings;

namespace SmartHire.Infrastructure.Persistence;

internal static class OnboardingTemplateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var template = model.Entity<StoredOnboardingTemplate>();
        template.ToTable("onboarding_templates", table => table.HasCheckConstraint("ck_onboarding_templates_version", "version >= 1"));
        template.HasKey(row => row.Id);
        template.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        template.Property(row => row.OrganizationId).HasColumnName("organization_id");
        template.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        template.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        template.Property(row => row.ArchivedAt).HasColumnName("archived_at");
        template.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        template.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id }).HasFilter("archived_at IS NULL");

        var revision = model.Entity<StoredOnboardingTemplateRevision>();
        revision.ToTable("onboarding_template_revisions", table => table.HasCheckConstraint("ck_onboarding_template_revisions_content",
            "version >= 1 AND btrim(name) <> '' AND jsonb_typeof(tasks) = 'array' AND jsonb_array_length(tasks) BETWEEN 1 AND 50"));
        revision.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.Version).HasColumnName("version");
        revision.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        revision.Property(row => row.TasksJson).HasColumnName("tasks").HasColumnType("jsonb");
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.HasOne<StoredOnboardingTemplate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var application = model.Entity<StoredOnboardingTemplateApplication>();
        application.ToTable("onboarding_template_applications");
        application.HasKey(row => new { row.OrganizationId, row.OnboardingId, row.TemplateId, row.TemplateVersion });
        application.Property(row => row.OrganizationId).HasColumnName("organization_id");
        application.Property(row => row.OnboardingId).HasColumnName("onboarding_id");
        application.Property(row => row.TemplateId).HasColumnName("template_id");
        application.Property(row => row.TemplateVersion).HasColumnName("template_version");
        application.Property(row => row.AppliedByMembershipId).HasColumnName("applied_by_membership_id");
        application.Property(row => row.AppliedAt).HasColumnName("applied_at");
        application.HasOne<Onboarding>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OnboardingId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        application.HasOne<StoredOnboardingTemplateRevision>().WithMany()
            .HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.TemplateVersion }).OnDelete(DeleteBehavior.Restrict);
        application.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AppliedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
