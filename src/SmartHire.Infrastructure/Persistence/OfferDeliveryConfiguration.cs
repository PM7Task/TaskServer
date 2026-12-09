using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredOfferDelivery(Guid OrganizationId, Guid OfferId, int Revision, int Version,
    Guid RecipientUserId, Guid SenderMembershipId, DateTimeOffset SentAt);

internal sealed class OfferDeliveryConfiguration : IEntityTypeConfiguration<StoredOfferDelivery>
{
    public void Configure(EntityTypeBuilder<StoredOfferDelivery> builder)
    {
        builder.ToTable("offer_deliveries", table => table.HasCheckConstraint("ck_offer_delivery_version", "version > revision"));
        builder.HasKey(row => new { row.OrganizationId, row.OfferId, row.Revision });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.OfferId).HasColumnName("offer_id");
        builder.Property(row => row.Revision).HasColumnName("revision");
        builder.Property(row => row.Version).HasColumnName("version");
        builder.Property(row => row.RecipientUserId).HasColumnName("recipient_user_id");
        builder.Property(row => row.SenderMembershipId).HasColumnName("sender_membership_id");
        builder.Property(row => row.SentAt).HasColumnName("sent_at");
        builder.HasOne<OfferRevision>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId, row.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.RecipientUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.SenderMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.RecipientUserId, row.SentAt, row.OfferId });
    }
}
