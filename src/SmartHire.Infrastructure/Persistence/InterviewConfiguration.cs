using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record InterviewReservation(Guid OrganizationId, Guid InterviewId, Guid SubjectId, Guid? MembershipId)
{
    public DateTimeOffset? StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }
}

internal static class InterviewConfiguration
{
    public const string ScheduleConstraint = "ex_interview_reservation_overlap";

    public static void Apply(ModelBuilder model)
    {
        var interview = model.Entity<Interview>();
        interview.ToTable("interviews", table =>
        {
            table.HasCheckConstraint("ck_interview_time",
                "(start_at IS NULL AND end_at IS NULL) OR (start_at IS NOT NULL AND end_at IS NOT NULL AND created_at <= start_at AND start_at < end_at)");
            table.HasCheckConstraint("ck_interview_version", "version >= 1");
            table.HasCheckConstraint("ck_interview_schedule_version", "schedule_version BETWEEN 1 AND version AND " +
                "(reminder_sent_for_schedule IS NULL OR reminder_sent_for_schedule BETWEEN 1 AND schedule_version)");
        });
        interview.HasKey(row => row.Id);
        interview.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        interview.Property(row => row.OrganizationId).HasColumnName("organization_id");
        interview.Property(row => row.ApplicationId).HasColumnName("application_id");
        interview.Property(row => row.StartAt).HasColumnName("start_at");
        interview.Property(row => row.EndAt).HasColumnName("end_at");
        interview.Property(row => row.Mode).HasColumnName("mode").HasConversion<string>().HasMaxLength(16);
        interview.Property(row => row.LocationOrJoinUrl).HasColumnName("location_or_join_url").HasMaxLength(1000);
        interview.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        interview.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        interview.Property(row => row.ScheduleVersion).HasColumnName("schedule_version").HasDefaultValue(1);
        interview.Property<int?>("ReminderSentForSchedule").HasColumnName("reminder_sent_for_schedule");
        interview.Property(row => row.CreatedAt).HasColumnName("created_at");
        interview.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        interview.HasIndex(row => new { row.OrganizationId, row.StartAt, row.Id });
        interview.HasIndex(row => new { row.StartAt, row.Id })
            .HasFilter("reminder_sent_for_schedule IS DISTINCT FROM schedule_version AND status IN ('Scheduled', 'Confirmed') AND start_at IS NOT NULL");

        var reservation = model.Entity<InterviewReservation>();
        reservation.ToTable("interview_reservations", table => table.HasCheckConstraint("ck_interview_reservation_time",
            "(start_at IS NULL AND end_at IS NULL) OR (start_at IS NOT NULL AND end_at IS NOT NULL AND start_at < end_at)"));
        reservation.HasKey(row => new { row.OrganizationId, row.InterviewId, row.SubjectId });
        reservation.Property(row => row.OrganizationId).HasColumnName("organization_id");
        reservation.Property(row => row.InterviewId).HasColumnName("interview_id");
        reservation.Property(row => row.SubjectId).HasColumnName("subject_id");
        reservation.Property(row => row.MembershipId).HasColumnName("membership_id");
        reservation.Property(row => row.StartAt).HasColumnName("start_at");
        reservation.Property(row => row.EndAt).HasColumnName("end_at");
        reservation.Property(row => row.ReleasedAt).HasColumnName("released_at");
        reservation.HasOne<Interview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        reservation.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        reservation.HasIndex(row => new { row.OrganizationId, row.InterviewId }).IsUnique().HasFilter("membership_id IS NULL");
    }
}
