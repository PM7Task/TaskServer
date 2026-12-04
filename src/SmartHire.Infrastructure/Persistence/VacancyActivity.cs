using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record VacancyActivity(Guid VacancyId, int Version, Guid ActorMembershipId, string Action, VacancyStatus Status,
    DateTimeOffset OccurredAt, string? Reason, Guid? AssignedRecruiterMembershipId = null);

internal sealed class VacancyActivityConfiguration : IEntityTypeConfiguration<VacancyActivity>
{
    public void Configure(EntityTypeBuilder<VacancyActivity> builder)
    {
        builder.ToTable("vacancy_activity");
        builder.HasKey(row => new { row.VacancyId, row.Version });
        builder.Property(row => row.VacancyId).HasColumnName("vacancy_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.ActorMembershipId).HasColumnName("actor_membership_id");
        builder.Property(row => row.Action).HasColumnName("action").HasMaxLength(32);
        builder.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(Vacancy.MaxApprovalRejectionReasonLength);
        builder.Property(row => row.AssignedRecruiterMembershipId).HasColumnName("assigned_recruiter_membership_id");
        builder.HasOne<Vacancy>().WithMany().HasForeignKey(row => row.VacancyId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => row.ActorMembershipId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => row.AssignedRecruiterMembershipId).OnDelete(DeleteBehavior.Restrict);
    }
}
