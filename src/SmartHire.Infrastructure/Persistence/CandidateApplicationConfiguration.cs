using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredApplicationEvent(Guid ApplicationId, int Version, Guid StageId, ApplicationStage CanonicalStage,
    string? StatusReason, DateTimeOffset OccurredAt, string? TransitionReason = null);

internal enum ApplicationSubmissionRoute { Apply, CandidateImport }

internal sealed record StoredApplicationSubmission(Guid OrganizationId, Guid ActorId, ApplicationSubmissionRoute Route, Guid CandidateId, Guid Key, Guid ApplicationId,
    DateTimeOffset ExpiresAt)
{
    public CandidateApplication Application { get; init; } = null!;
}

internal static class CandidateApplicationConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var application = model.Entity<CandidateApplication>();
        application.ToTable("applications", table =>
        {
            table.HasCheckConstraint("ck_applications_version", "version >= 1");
            table.HasCheckConstraint("ck_applications_dates", "updated_at >= created_at");
            table.HasCheckConstraint("ck_applications_pipeline_entry",
                "num_nonnulls(pipeline_template_id, pipeline_template_version, pipeline_entry_stage_id) IN (0, 3)");
            table.HasCheckConstraint("ck_applications_stage_assignee", "stage_assignee_membership_id IS NULL OR stage_assignee_role IS NOT NULL");
        });
        application.HasKey(row => row.Id);
        application.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        application.Property(row => row.OrganizationId).HasColumnName("organization_id");
        application.Property(row => row.VacancyId).HasColumnName("vacancy_id");
        application.Property(row => row.CandidateId).HasColumnName("candidate_id");
        application.Property(row => row.VacancyTitle).HasColumnName("vacancy_title").HasMaxLength(200);
        application.Property(row => row.PublicationId).HasColumnName("publication_id");
        application.Property(row => row.PipelineTemplateId).HasColumnName("pipeline_template_id");
        application.Property(row => row.PipelineTemplateVersion).HasColumnName("pipeline_template_version");
        application.Property(row => row.PipelineEntryStageId).HasColumnName("pipeline_entry_stage_id");
        application.Property(row => row.StageId).HasColumnName("stage_id");
        application.Property(row => row.CanonicalStage).HasColumnName("canonical_stage").HasConversion<string>().HasMaxLength(32);
        application.Property(row => row.StageDueAt).HasColumnName("stage_due_at");
        application.Property(row => row.StageAssigneeRole).HasColumnName("stage_assignee_role").HasConversion<string>().HasMaxLength(32);
        application.Property(row => row.StageAssigneeMembershipId).HasColumnName("stage_assignee_membership_id");
        application.Property(row => row.RejectionReason).HasColumnName("rejection_reason").HasMaxLength(1000);
        application.Property(row => row.StatusReason).HasColumnName("status_reason").HasMaxLength(64);
        application.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        application.Property(row => row.CreatedAt).HasColumnName("created_at");
        application.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        application.HasOne<Vacancy>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.VacancyId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        application.HasOne<VacancyPublication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.VacancyId, row.PublicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.VacancyId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        application.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, Id = row.CandidateId })
            .OnDelete(DeleteBehavior.Restrict);
        application.HasOne<StoredPipelineStage>().WithMany()
            .HasForeignKey(row => new { row.OrganizationId, row.PipelineTemplateId, row.PipelineTemplateVersion, row.PipelineEntryStageId })
            .OnDelete(DeleteBehavior.Restrict);
        application.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.StageAssigneeMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        application.HasIndex(row => new { row.CandidateId, row.VacancyId }).IsUnique()
            .HasFilter($"canonical_stage NOT IN ('Hired', 'Rejected', 'Withdrawn') AND status_reason IS DISTINCT FROM '{CandidateApplication.TransferredReason}'");
        application.HasIndex(row => new { row.CandidateId, row.UpdatedAt, row.Id });
        application.HasIndex(row => new { row.OrganizationId, row.CanonicalStage, row.UpdatedAt });

        var history = model.Entity<StoredApplicationEvent>();
        history.ToTable("stage_history");
        history.HasKey(row => new { row.ApplicationId, row.Version });
        history.Property(row => row.ApplicationId).HasColumnName("application_id");
        history.Property(row => row.Version).HasColumnName("version");
        history.Property(row => row.StageId).HasColumnName("stage_id");
        history.Property(row => row.CanonicalStage).HasColumnName("canonical_stage").HasConversion<string>().HasMaxLength(32);
        history.Property(row => row.StatusReason).HasColumnName("status_reason").HasMaxLength(64);
        history.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        history.Property(row => row.TransitionReason).HasColumnName("transition_reason").HasMaxLength(1000);
        history.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => row.ApplicationId).OnDelete(DeleteBehavior.Restrict);

        var submission = model.Entity<StoredApplicationSubmission>();
        submission.ToTable("application_submissions");
        submission.HasKey(row => new { row.OrganizationId, row.ActorId, row.Route, row.Key });
        submission.Property(row => row.OrganizationId).HasColumnName("organization_id");
        submission.Property(row => row.CandidateId).HasColumnName("candidate_id");
        submission.Property(row => row.ActorId).HasColumnName("actor_id");
        submission.Property(row => row.Route).HasColumnName("route").HasConversion<string>().HasMaxLength(32);
        submission.Property(row => row.Key).HasColumnName("key");
        submission.Property(row => row.ApplicationId).HasColumnName("application_id");
        submission.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        submission.HasIndex(row => new { row.OrganizationId, row.ExpiresAt });
        submission.HasOne(row => row.Application).WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        submission.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, Id = row.CandidateId })
            .OnDelete(DeleteBehavior.Restrict);
        submission.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.ActorId).OnDelete(DeleteBehavior.Restrict);
    }
}
