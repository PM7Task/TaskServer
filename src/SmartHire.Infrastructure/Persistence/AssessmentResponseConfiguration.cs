using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredAssessmentAnswer(Guid OrganizationId, Guid AssignmentId, Guid QuestionId, string? Text, Guid[] OptionIds);
internal sealed record StoredAssessmentReview(Guid OrganizationId, Guid AssignmentId, Guid ReviewerMembershipId, DateTimeOffset ReviewedAt, string Comment);
internal sealed record StoredAssessmentScore(Guid OrganizationId, Guid AssignmentId, Guid CriterionId, int Score, int MaxScore);

internal static class AssessmentResponseConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var answer = model.Entity<StoredAssessmentAnswer>();
        answer.ToTable("assessment_answers", table => table.HasCheckConstraint("ck_assessment_answer_value", """
            (text IS NOT NULL AND btrim(text) <> '' AND cardinality(option_ids) = 0)
            OR (text IS NULL AND cardinality(option_ids) BETWEEN 1 AND 12)
            """));
        answer.HasKey(row => new { row.OrganizationId, row.AssignmentId, row.QuestionId });
        answer.Property(row => row.OrganizationId).HasColumnName("organization_id");
        answer.Property(row => row.AssignmentId).HasColumnName("assignment_id");
        answer.Property(row => row.QuestionId).HasColumnName("question_id");
        answer.Property(row => row.Text).HasColumnName("text").HasMaxLength(8000);
        answer.Property(row => row.OptionIds).HasColumnName("option_ids");
        answer.HasOne<AssessmentAssignment>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AssignmentId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var review = model.Entity<StoredAssessmentReview>();
        review.ToTable("assessment_reviews", table => table.HasCheckConstraint("ck_assessment_review_comment", "btrim(comment) <> ''"));
        review.HasKey(row => new { row.OrganizationId, row.AssignmentId });
        review.Property(row => row.OrganizationId).HasColumnName("organization_id");
        review.Property(row => row.AssignmentId).HasColumnName("assignment_id");
        review.Property(row => row.ReviewerMembershipId).HasColumnName("reviewer_membership_id");
        review.Property(row => row.ReviewedAt).HasColumnName("reviewed_at");
        review.Property(row => row.Comment).HasColumnName("comment").HasMaxLength(2000);
        review.HasOne<AssessmentAssignment>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AssignmentId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        review.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ReviewerMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var score = model.Entity<StoredAssessmentScore>();
        score.ToTable("assessment_scores", table => table.HasCheckConstraint("ck_assessment_score_range",
            "max_score BETWEEN 1 AND 100 AND score BETWEEN 0 AND max_score"));
        score.HasKey(row => new { row.OrganizationId, row.AssignmentId, row.CriterionId });
        score.Property(row => row.OrganizationId).HasColumnName("organization_id");
        score.Property(row => row.AssignmentId).HasColumnName("assignment_id");
        score.Property(row => row.CriterionId).HasColumnName("criterion_id");
        score.Property(row => row.Score).HasColumnName("score");
        score.Property(row => row.MaxScore).HasColumnName("max_score");
        score.HasOne<StoredAssessmentReview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AssignmentId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
