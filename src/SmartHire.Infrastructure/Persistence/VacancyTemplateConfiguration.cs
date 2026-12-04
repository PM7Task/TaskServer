using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal static class VacancyTemplateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var template = model.Entity<VacancyTemplate>();
        template.ToTable("vacancy_templates", table => table.HasCheckConstraint("ck_vacancy_templates_version", "version >= 1"));
        template.HasKey(row => row.Id);
        template.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        template.Property(row => row.OrganizationId).HasColumnName("organization_id");
        template.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        template.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        template.Property(row => row.ArchivedAt).HasColumnName("archived_at");
        template.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        template.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id }).HasFilter("archived_at IS NULL");

        var revision = model.Entity<VacancyTemplateVersion>();
        revision.ToTable("vacancy_template_versions", table => table.HasCheckConstraint("ck_vacancy_template_versions_version", "version >= 1"));
        revision.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version });
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.Version).HasColumnName("version");
        revision.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        revision.Property(row => row.Title).HasColumnName("title").HasMaxLength(200);
        revision.Property(row => row.Location).HasColumnName("location").HasMaxLength(160);
        revision.Property(row => row.EmploymentType).HasColumnName("employment_type").HasConversion<string>().HasMaxLength(32);
        revision.Property(row => row.Description).HasColumnName("description");
        revision.Property(row => row.Requirements).HasColumnName("requirements").HasColumnType("text[]");
        revision.Property(row => row.Responsibilities).HasColumnName("responsibilities").HasColumnType("text[]");
        revision.Property(row => row.Criteria).HasColumnName("criteria").HasColumnType("text[]");
        revision.Property(row => row.SalaryMinMinor).HasColumnName("salary_min_minor");
        revision.Property(row => row.SalaryMaxMinor).HasColumnName("salary_max_minor");
        revision.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3);
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.HasOne<VacancyTemplate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
