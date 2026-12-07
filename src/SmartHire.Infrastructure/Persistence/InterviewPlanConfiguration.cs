using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredInterviewPlan(Guid OrganizationId, Guid InterviewId, int Version, Guid AuthorMembershipId,
    string Content, DateTimeOffset OccurredAt);

internal sealed class InterviewPlanConfiguration : IEntityTypeConfiguration<StoredInterviewPlan>
{
    public void Configure(EntityTypeBuilder<StoredInterviewPlan> builder)
    {
        builder.ToTable("interview_question_plans", table => table.HasCheckConstraint("ck_interview_question_plan_version", "version >= 2"));
        builder.HasKey(row => new { row.OrganizationId, row.InterviewId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.InterviewId).HasColumnName("interview_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        builder.Property(row => row.Content).HasColumnName("content").HasColumnType("jsonb");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<Interview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
