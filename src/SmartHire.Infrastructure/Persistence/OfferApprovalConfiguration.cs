using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredOfferApproval(Guid OrganizationId, Guid OfferId, int Version, int Revision, OfferApprovalAction Action,
    Guid AuthorMembershipId, DateTimeOffset OccurredAt, string? Reason);

internal sealed class OfferApprovalConfiguration : IEntityTypeConfiguration<StoredOfferApproval>
{
    public void Configure(EntityTypeBuilder<StoredOfferApproval> builder)
    {
        builder.ToTable("offer_approvals", table => table.HasCheckConstraint("ck_offer_approval_action", """
            version > revision AND
            ((action = 'Rejected' AND reason IS NOT NULL AND btrim(reason) <> '')
                OR (action IN ('Approved', 'Submitted') AND reason IS NULL))
            """));
        builder.HasKey(row => new { row.OrganizationId, row.OfferId, row.Version });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.OfferId).HasColumnName("offer_id");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.Revision).HasColumnName("revision");
        builder.Property(row => row.Action).HasColumnName("action").HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at");
        builder.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        builder.HasOne<OfferRevision>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId, row.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.OfferId, row.Revision, row.Version });
    }
}
