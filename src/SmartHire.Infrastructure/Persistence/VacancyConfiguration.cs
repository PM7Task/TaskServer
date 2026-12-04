using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class VacancyConfiguration : IEntityTypeConfiguration<Vacancy>
{
    public void Configure(EntityTypeBuilder<Vacancy> builder)
    {
        builder.ToTable("vacancies", table =>
        {
            table.HasCheckConstraint("ck_vacancies_version", "version >= 1");
            table.HasCheckConstraint("ck_vacancies_publication", "status <> 'Published' OR published_at IS NOT NULL");
            table.HasCheckConstraint("ck_vacancies_approval", "published_at IS NULL OR (approved_at IS NOT NULL AND published_at >= approved_at)");
            table.HasCheckConstraint("ck_vacancies_assignments", "(recruiter_membership_id IS NULL) = (hiring_manager_membership_id IS NULL)");
            table.HasCheckConstraint("ck_vacancies_template", "(template_id IS NULL) = (template_version IS NULL)");
            table.HasCheckConstraint("ck_vacancies_salary", """
                (salary_min_minor IS NULL OR salary_min_minor >= 0)
                AND (salary_max_minor IS NULL OR salary_max_minor >= 0)
                AND (salary_min_minor IS NULL OR salary_max_minor IS NULL OR salary_min_minor <= salary_max_minor)
                AND ((salary_min_minor IS NULL AND salary_max_minor IS NULL) = (currency IS NULL))
                AND (currency IS NULL OR currency ~ '^[A-Z]{3}$')
                """);
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.TemplateId).HasColumnName("template_id");
        builder.Property(row => row.TemplateVersion).HasColumnName("template_version");
        builder.Property(row => row.DepartmentId).HasColumnName("department_id");
        builder.Property(row => row.RecruiterMembershipId).HasColumnName("recruiter_membership_id");
        builder.Property(row => row.HiringManagerMembershipId).HasColumnName("hiring_manager_membership_id");
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(row => row.Location).HasColumnName("location").HasMaxLength(160).IsRequired();
        builder.Property(row => row.EmploymentType).HasColumnName("employment_type").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.Description).HasColumnName("description");
        builder.Property(row => row.Requirements).HasColumnName("requirements").HasColumnType("text[]");
        builder.Property(row => row.Responsibilities).HasColumnName("responsibilities").HasColumnType("text[]");
        builder.Property(row => row.Criteria).HasColumnName("criteria").HasColumnType("text[]");
        builder.Property(row => row.SalaryMinMinor).HasColumnName("salary_min_minor");
        builder.Property(row => row.SalaryMaxMinor).HasColumnName("salary_max_minor");
        builder.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3);
        builder.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.Property(row => row.ApprovedAt).HasColumnName("approved_at");
        builder.Property(row => row.PublishedAt).HasColumnName("published_at");
        builder.Property(row => row.ClosedAt).HasColumnName("closed_at");
        builder.Property(row => row.ApprovalRejectionReason).HasColumnName("approval_rejection_reason")
            .HasMaxLength(Vacancy.MaxApprovalRejectionReasonLength);
        builder.HasOne(row => row.Organization).WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<VacancyTemplateVersion>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.TemplateVersion })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.DepartmentId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.RecruiterMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.HiringManagerMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.Status, row.UpdatedAt });
        builder.HasIndex(row => new { row.Status, row.UpdatedAt, row.Id });
    }
}
