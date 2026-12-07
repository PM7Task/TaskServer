using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Interviews;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal enum InterviewAction { Confirm, Cancel, Reschedule, Complete, NoShow }

internal sealed record StoredInterviewActivity(Guid OrganizationId, Guid InterviewId, int Version, Guid UserId, InterviewAction Action,
    string? Reason, DateTimeOffset? PreviousStartAt, DateTimeOffset? PreviousEndAt, DateTimeOffset OccurredAt);

internal sealed class InterviewActivityConfiguration : IEntityTypeConfiguration<StoredInterviewActivity>
{
    public void Configure(EntityTypeBuilder<StoredInterviewActivity> builder)
    {
        builder.ToTable("interview_activity", table => table.HasCheckConstraint("ck_interview_activity_version", "version >= 2"));
        builder.HasKey(row => new { row.OrganizationId, row.InterviewId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.InterviewId).HasColumnName("interview_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.UserId).HasColumnName("user_id");
        builder.Property(row => row.Action).HasColumnName("action").HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(row => row.PreviousStartAt).HasColumnName("previous_start_at");
        builder.Property(row => row.PreviousEndAt).HasColumnName("previous_end_at");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<Interview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
