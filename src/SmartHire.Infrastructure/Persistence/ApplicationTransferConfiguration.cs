using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredApplicationTransfer(Guid Id, Guid OrganizationId, Guid SourceApplicationId, Guid TargetApplicationId,
    Guid ActorMembershipId, string Reason, DateTimeOffset OccurredAt);

internal sealed class ApplicationTransferConfiguration : IEntityTypeConfiguration<StoredApplicationTransfer>
{
    public void Configure(EntityTypeBuilder<StoredApplicationTransfer> builder)
    {
        builder.ToTable("application_transfers", table =>
            table.HasCheckConstraint("ck_application_transfer_pair", "source_application_id <> target_application_id"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.SourceApplicationId).HasColumnName("source_application_id");
        builder.Property(row => row.TargetApplicationId).HasColumnName("target_application_id");
        builder.Property(row => row.ActorMembershipId).HasColumnName("actor_membership_id");
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, ApplicationId = row.SourceApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, ApplicationId = row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, ApplicationId = row.TargetApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, ApplicationId = row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ActorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.SourceApplicationId }).IsUnique();
        builder.HasIndex(row => new { row.OrganizationId, row.TargetApplicationId }).IsUnique();
    }
}
