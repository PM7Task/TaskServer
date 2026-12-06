using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredStageAssignment(Guid OrganizationId, Guid ApplicationId, int Version, Guid StageId, Guid ChangedByMembershipId,
    Guid? PreviousMembershipId, Guid? MembershipId, string Reason, DateTimeOffset OccurredAt);

internal sealed class StageAssignmentConfiguration : IEntityTypeConfiguration<StoredStageAssignment>
{
    public void Configure(EntityTypeBuilder<StoredStageAssignment> builder)
    {
        builder.ToTable("application_stage_assignments", table =>
        {
            table.HasCheckConstraint("ck_application_stage_assignment_version", "version >= 2");
            table.HasCheckConstraint("ck_application_stage_assignment_change", "previous_membership_id IS DISTINCT FROM membership_id");
        });
        builder.HasKey(row => new { row.OrganizationId, row.ApplicationId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ApplicationId).HasColumnName("application_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.StageId).HasColumnName("stage_id");
        builder.Property(row => row.ChangedByMembershipId).HasColumnName("changed_by_membership_id");
        builder.Property(row => row.PreviousMembershipId).HasColumnName("previous_membership_id");
        builder.Property(row => row.MembershipId).HasColumnName("membership_id");
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ChangedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.PreviousMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
