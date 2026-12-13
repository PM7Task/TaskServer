using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal enum ApplicationOutboxEvent { Submitted, StageChanged, Withdrawn, Transferred, ReceivedByTransfer }

internal sealed record ApplicationOutboxMessage(Guid Id, Guid OrganizationId, Guid ApplicationId, int Version, Guid CandidateId,
    ApplicationOutboxEvent Event, ApplicationStage Stage, DateTimeOffset OccurredAt)
{
    public int Attempts { get; set; }
    public DateTimeOffset AvailableAt { get; set; } = OccurredAt;
    public DateTimeOffset? ProcessedAt { get; set; }
    public DateTimeOffset? DeadLetteredAt { get; set; }
}

internal enum ApplicationNotificationType { NewApplication, ApplicationStatusChanged, InterviewReminder, OfferResponded, ApplicationCommentMentioned }

internal sealed record StoredApplicationNotification(Guid Id, Guid OrganizationId, Guid ApplicationId, Guid UserId, Guid? MembershipId,
    ApplicationNotificationType Type, ApplicationStage Stage, DateTimeOffset CreatedAt)
{
    public DateTimeOffset? ReadAt { get; set; }
    public Guid? InterviewId { get; init; }
    public int? InterviewScheduleVersion { get; init; }
}

internal static class ApplicationOutboxConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var message = model.Entity<ApplicationOutboxMessage>();
        message.ToTable("outbox_messages", table =>
        {
            table.HasCheckConstraint("ck_outbox_attempts", "attempts >= 0");
            table.HasCheckConstraint("ck_outbox_result", "num_nonnulls(processed_at, dead_lettered_at) <= 1");
        });
        message.HasKey(row => row.Id);
        message.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        message.Property(row => row.OrganizationId).HasColumnName("organization_id");
        message.Property(row => row.ApplicationId).HasColumnName("application_id");
        message.Property(row => row.Version).HasColumnName("version");
        message.Property(row => row.CandidateId).HasColumnName("candidate_id");
        message.Property(row => row.Event).HasColumnName("event").HasConversion<string>().HasMaxLength(32);
        message.Property(row => row.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(32);
        message.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        message.Property(row => row.Attempts).HasColumnName("attempts");
        message.Property(row => row.AvailableAt).HasColumnName("available_at");
        message.Property(row => row.ProcessedAt).HasColumnName("processed_at");
        message.Property(row => row.DeadLetteredAt).HasColumnName("dead_lettered_at");
        message.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        message.HasOne<StoredApplicationEvent>().WithMany().HasForeignKey(row => new { row.ApplicationId, row.Version })
            .OnDelete(DeleteBehavior.Restrict);
        message.HasIndex(row => new { row.ApplicationId, row.Version }).IsUnique();
        message.HasIndex(row => new { row.AvailableAt, row.Id }).HasFilter("processed_at IS NULL AND dead_lettered_at IS NULL");

        var notification = model.Entity<StoredApplicationNotification>();
        notification.ToTable("notifications", table => table.HasCheckConstraint("ck_notification_interview",
            "(type = 'InterviewReminder' AND interview_id IS NOT NULL AND interview_schedule_version > 0 AND interview_schedule_version IS NOT NULL) OR " +
            "(type <> 'InterviewReminder' AND interview_id IS NULL AND interview_schedule_version IS NULL)"));
        notification.HasKey(row => row.Id);
        notification.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        notification.Property(row => row.OrganizationId).HasColumnName("organization_id");
        notification.Property(row => row.ApplicationId).HasColumnName("application_id");
        notification.Property(row => row.UserId).HasColumnName("user_id");
        notification.Property(row => row.MembershipId).HasColumnName("membership_id");
        notification.Property(row => row.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(32);
        notification.Property(row => row.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(32);
        notification.Property(row => row.CreatedAt).HasColumnName("created_at");
        notification.Property(row => row.ReadAt).HasColumnName("read_at");
        notification.Property(row => row.InterviewId).HasColumnName("interview_id");
        notification.Property(row => row.InterviewScheduleVersion).HasColumnName("interview_schedule_version");
        notification.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        notification.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        notification.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        notification.HasOne<Interview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        notification.HasIndex(row => new { row.InterviewId, row.InterviewScheduleVersion, row.UserId, row.MembershipId })
            .IsUnique().AreNullsDistinct(false).HasFilter("interview_id IS NOT NULL");
        notification.HasIndex(row => new { row.UserId, row.MembershipId, row.CreatedAt, row.Id });
    }
}
