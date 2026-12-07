using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredEvaluationScore(Guid OrganizationId, Guid EvaluationId, Guid CriterionId)
{
    public int Score { get; set; }
}

internal sealed record StoredEvaluationRevision(Guid OrganizationId, Guid EvaluationId, int PreviousVersion, Guid AuthorMembershipId,
    string PreviousContent, string Reason, DateTimeOffset CreatedAt);

internal static class InterviewEvaluationConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var round = model.Entity<InterviewEvaluationRound>();
        round.ToTable("evaluation_rounds", table =>
        {
            table.HasCheckConstraint("ck_evaluation_round_state", """
                (version = 1 AND num_nonnulls(closed_at, closed_by_membership_id, decision, reason, override_reason) = 0
                    AND cardinality(missing_evaluator_membership_ids) = 0)
                OR (version = 2 AND num_nonnulls(closed_at, closed_by_membership_id, decision, reason) = 4 AND btrim(reason) <> ''
                    AND ((cardinality(missing_evaluator_membership_ids) = 0 AND override_reason IS NULL)
                        OR (cardinality(missing_evaluator_membership_ids) > 0 AND override_reason IS NOT NULL AND btrim(override_reason) <> '')))
                """);
        });
        round.HasKey(row => new { row.OrganizationId, row.InterviewId });
        round.Property(row => row.OrganizationId).HasColumnName("organization_id");
        round.Property(row => row.InterviewId).HasColumnName("interview_id");
        round.Property(row => row.PlanVersion).HasColumnName("plan_version");
        round.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        round.Property(row => row.Decision).HasColumnName("decision").HasConversion<string>().HasMaxLength(16);
        round.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(2000);
        round.Property(row => row.OverrideReason).HasColumnName("override_reason").HasMaxLength(2000);
        round.Property(row => row.MissingEvaluatorMembershipIds).HasColumnName("missing_evaluator_membership_ids").IsRequired();
        round.Property(row => row.ClosedAt).HasColumnName("closed_at");
        round.Property(row => row.ClosedByMembershipId).HasColumnName("closed_by_membership_id");
        round.HasOne<StoredInterviewPlan>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId, Version = row.PlanVersion })
            .OnDelete(DeleteBehavior.Restrict);
        round.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ClosedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var evaluation = model.Entity<InterviewEvaluation>();
        evaluation.ToTable("interview_evaluations", table =>
        {
            table.HasCheckConstraint("ck_interview_evaluation_version", "version >= 1");
            table.HasCheckConstraint("ck_interview_evaluation_submission", """
                (status = 'Draft' AND submitted_at IS NULL)
                OR (status IN ('Submitted', 'Locked') AND submitted_at IS NOT NULL AND submitted_at >= created_at
                    AND comment IS NOT NULL AND btrim(comment) <> '')
                """);
        });
        evaluation.HasKey(row => row.Id);
        evaluation.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        evaluation.Property(row => row.OrganizationId).HasColumnName("organization_id");
        evaluation.Property(row => row.InterviewId).HasColumnName("interview_id");
        evaluation.Property(row => row.EvaluatorMembershipId).HasColumnName("evaluator_membership_id");
        evaluation.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        evaluation.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        evaluation.Property(row => row.CreatedAt).HasColumnName("created_at");
        evaluation.Property(row => row.SubmittedAt).HasColumnName("submitted_at");
        evaluation.Property(row => row.Comment).HasColumnName("comment").HasMaxLength(2000);
        evaluation.HasIndex(row => new { row.OrganizationId, row.InterviewId, row.EvaluatorMembershipId }).IsUnique();
        evaluation.HasOne<InterviewEvaluationRound>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .OnDelete(DeleteBehavior.Restrict);
        evaluation.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.EvaluatorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var score = model.Entity<StoredEvaluationScore>();
        score.ToTable("evaluation_scores", table => table.HasCheckConstraint("ck_evaluation_score_range", "score BETWEEN 1 AND 5"));
        score.HasKey(row => new { row.OrganizationId, row.EvaluationId, row.CriterionId });
        score.Property(row => row.OrganizationId).HasColumnName("organization_id");
        score.Property(row => row.EvaluationId).HasColumnName("evaluation_id");
        score.Property(row => row.CriterionId).HasColumnName("criterion_id");
        score.Property(row => row.Score).HasColumnName("score");
        score.HasOne<InterviewEvaluation>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.EvaluationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var revision = model.Entity<StoredEvaluationRevision>();
        revision.ToTable("evaluation_revisions", table => table.HasCheckConstraint("ck_evaluation_revision",
            "previous_version > 1 AND btrim(reason) <> ''"));
        revision.HasKey(row => new { row.OrganizationId, row.EvaluationId, row.PreviousVersion });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.EvaluationId).HasColumnName("evaluation_id");
        revision.Property(row => row.PreviousVersion).HasColumnName("previous_version");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.Property(row => row.PreviousContent).HasColumnName("previous_content").HasColumnType("jsonb");
        revision.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(2000);
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.HasOne<InterviewEvaluation>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.EvaluationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
