using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal static class RecruitingCandidateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var candidate = model.Entity<RecruitingCandidate>();
        candidate.ToTable("candidates", table =>
        {
            table.HasCheckConstraint("ck_candidates_intake", """
                (user_id IS NOT NULL AND user_id = id AND intake_vacancy_id IS NULL AND email IS NULL)
                OR (user_id IS NULL AND intake_vacancy_id IS NOT NULL AND email IS NOT NULL)
                """);
            table.HasCheckConstraint("ck_candidates_merge", "merged_into_candidate_id IS NULL OR (user_id IS NULL AND merged_into_candidate_id <> id)");
            table.HasCheckConstraint("ck_candidates_version", "version >= 1");
        });
        candidate.HasKey(row => new { row.OrganizationId, row.Id });
        candidate.Property(row => row.OrganizationId).HasColumnName("organization_id");
        candidate.Property(row => row.Id).HasColumnName("id");
        candidate.Property(row => row.UserId).HasColumnName("user_id");
        candidate.Property(row => row.IntakeVacancyId).HasColumnName("intake_vacancy_id");
        candidate.Property(row => row.DisplayName).HasColumnName("display_name").HasMaxLength(160);
        candidate.Property(row => row.Email).HasColumnName("email").HasMaxLength(254);
        candidate.Property(row => row.CreatedAt).HasColumnName("created_at");
        candidate.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        candidate.Property(row => row.MergedIntoCandidateId).HasColumnName("merged_into_candidate_id");
        candidate.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, Id = row.MergedIntoCandidateId })
            .OnDelete(DeleteBehavior.Restrict);
        candidate.HasIndex(row => new { row.OrganizationId, row.IntakeVacancyId });
        candidate.HasIndex(row => new { row.OrganizationId, row.IntakeVacancyId, row.Email }).IsUnique().HasFilter("email IS NOT NULL");
        candidate.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        candidate.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        candidate.HasOne<Vacancy>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.IntakeVacancyId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
