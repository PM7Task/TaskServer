using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredCandidateMerge(Guid Id, Guid OrganizationId, Guid SourceId, Guid TargetId, Guid ActorMembershipId,
    string Reason, int ApplicationsMoved, DateTimeOffset OccurredAt);

internal sealed class CandidateMergeConfiguration : IEntityTypeConfiguration<StoredCandidateMerge>
{
    public void Configure(EntityTypeBuilder<StoredCandidateMerge> builder)
    {
        builder.ToTable("candidate_merge_history", table => table.HasCheckConstraint("ck_candidate_merge_pair", "source_id <> target_id"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.SourceId).HasColumnName("source_id");
        builder.Property(row => row.TargetId).HasColumnName("target_id");
        builder.Property(row => row.ActorMembershipId).HasColumnName("actor_membership_id");
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(row => row.ApplicationsMoved).HasColumnName("applications_moved");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, Id = row.SourceId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, Id = row.TargetId })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ActorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.SourceId }).IsUnique();
    }
}
