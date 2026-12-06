using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredApplicationDecision(Guid OrganizationId, Guid ApplicationId, int Version, Guid MembershipId,
    ApplicationDecision Decision, string Reason, DateTimeOffset OccurredAt);

internal sealed class ApplicationDecisionConfiguration : IEntityTypeConfiguration<StoredApplicationDecision>
{
    public void Configure(EntityTypeBuilder<StoredApplicationDecision> builder)
    {
        builder.ToTable("application_decisions", table => table.HasCheckConstraint("ck_application_decision_version", "version >= 2"));
        builder.HasKey(row => new { row.OrganizationId, row.ApplicationId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ApplicationId).HasColumnName("application_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.MembershipId).HasColumnName("membership_id");
        builder.Property(row => row.Decision).HasColumnName("decision").HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.ApplicationId }).IsUnique().HasFilter("decision = 'Shortlist'");
    }
}
