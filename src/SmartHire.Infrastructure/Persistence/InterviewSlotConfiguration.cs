using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Interviews;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredInterviewSlot(Guid OrganizationId, Guid InterviewId, Guid Id, DateTimeOffset StartAt, DateTimeOffset EndAt)
{
    public int Version { get; set; } = 1;
}

internal sealed record StoredSlotBooking(Guid OrganizationId, Guid InterviewId, Guid SlotId, Guid Id)
{
    public DateTimeOffset? CancelledAt { get; set; }
}

internal sealed record StoredInterviewBookingRequest(Guid OrganizationId, Guid UserId, Guid Key, Guid InterviewId, Guid SlotId,
    DateTimeOffset StartAt, DateTimeOffset EndAt, int InterviewVersion, DateTimeOffset ExpiresAt);

internal static class InterviewSlotConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var slot = model.Entity<StoredInterviewSlot>();
        slot.ToTable("interview_slots", table => table.HasCheckConstraint("ck_interview_slot_time", "start_at < end_at"));
        slot.HasKey(row => new { row.OrganizationId, row.InterviewId, row.Id });
        slot.Property(row => row.OrganizationId).HasColumnName("organization_id");
        slot.Property(row => row.InterviewId).HasColumnName("interview_id");
        slot.Property(row => row.Id).HasColumnName("id");
        slot.Property(row => row.StartAt).HasColumnName("start_at");
        slot.Property(row => row.EndAt).HasColumnName("end_at");
        slot.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        slot.HasIndex(row => new { row.OrganizationId, row.InterviewId, row.StartAt, row.EndAt }).IsUnique();
        slot.HasOne<Interview>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var booking = model.Entity<StoredSlotBooking>();
        booking.ToTable("slot_bookings");
        booking.HasKey(row => row.Id);
        booking.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        booking.Property(row => row.OrganizationId).HasColumnName("organization_id");
        booking.Property(row => row.InterviewId).HasColumnName("interview_id");
        booking.Property(row => row.SlotId).HasColumnName("slot_id");
        booking.Property(row => row.CancelledAt).HasColumnName("cancelled_at");
        booking.HasOne<StoredInterviewSlot>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId, Id = row.SlotId })
            .OnDelete(DeleteBehavior.Restrict);
        booking.HasIndex(row => new { row.OrganizationId, row.InterviewId }).IsUnique().HasFilter("cancelled_at IS NULL");

        var receipt = model.Entity<StoredInterviewBookingRequest>();
        receipt.ToTable("interview_booking_requests");
        receipt.HasKey(row => new { row.OrganizationId, row.UserId, row.Key });
        receipt.Property(row => row.OrganizationId).HasColumnName("organization_id");
        receipt.Property(row => row.UserId).HasColumnName("user_id");
        receipt.Property(row => row.Key).HasColumnName("idempotency_key");
        receipt.Property(row => row.InterviewId).HasColumnName("interview_id");
        receipt.Property(row => row.SlotId).HasColumnName("slot_id");
        receipt.Property(row => row.StartAt).HasColumnName("start_at");
        receipt.Property(row => row.EndAt).HasColumnName("end_at");
        receipt.Property(row => row.InterviewVersion).HasColumnName("interview_version");
        receipt.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        receipt.HasOne<StoredInterviewSlot>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.InterviewId, Id = row.SlotId })
            .OnDelete(DeleteBehavior.Restrict);
        receipt.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        receipt.HasIndex(row => new { row.OrganizationId, row.ExpiresAt });
    }
}
