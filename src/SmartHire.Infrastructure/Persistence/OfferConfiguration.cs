using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record OfferDraftReceipt(Guid OrganizationId, Guid UserId, Guid Key, Guid OfferId, string RequestHash, DateTimeOffset ExpiresAt);

internal static class OfferConfiguration
{
    internal const string CurrentOfferIndex = "ux_offer_current_application";

    public static void Apply(ModelBuilder model)
    {
        var offer = model.Entity<Offer>();
        offer.ToTable("offers", table =>
        {
            table.HasCheckConstraint("ck_offer_version", "revision >= 1 AND version >= revision");
            table.HasCheckConstraint("ck_offer_updated", "created_at <= updated_at");
            table.HasCheckConstraint("ck_offer_status",
                "status IN ('Draft', 'PendingApproval', 'Approved', 'Sent', 'Accepted', 'Declined', 'Expired', 'Withdrawn')");
            table.HasCheckConstraint("ck_offer_withdrawal", """
                (status = 'Withdrawn' AND withdrawal_reason IS NOT NULL AND btrim(withdrawal_reason) <> '')
                OR (status <> 'Withdrawn' AND withdrawal_reason IS NULL)
                """);
        });
        offer.HasKey(row => row.Id);
        offer.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        offer.Property(row => row.OrganizationId).HasColumnName("organization_id");
        offer.Property(row => row.ApplicationId).HasColumnName("application_id");
        offer.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        offer.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        offer.Property(row => row.Revision).HasColumnName("revision");
        offer.Property(row => row.CreatedAt).HasColumnName("created_at");
        offer.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        offer.Property(row => row.WithdrawalReason).HasColumnName("withdrawal_reason").HasMaxLength(1000);
        offer.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        offer.HasIndex(row => new { row.OrganizationId, row.ApplicationId }).IsUnique().HasDatabaseName(CurrentOfferIndex)
            .HasFilter("status IN ('Draft', 'PendingApproval', 'Approved', 'Sent', 'Accepted')");
        offer.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id });

        var revision = model.Entity<OfferRevision>();
        revision.ToTable("offer_versions", table =>
        {
            table.HasCheckConstraint("ck_offer_revision_terms", "revision >= 1 AND compensation_minor > 0 AND currency ~ '^[A-Z]{3}$' AND btrim(conditions) <> ''");
            table.HasCheckConstraint("ck_offer_revision_template", "num_nonnulls(template_id, template_version) IN (0, 2)");
            table.HasCheckConstraint("ck_offer_revision_expiry", "expires_at IS NULL OR created_at < expires_at");
        });
        revision.HasKey(row => new { row.OrganizationId, row.OfferId, row.Revision });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.OfferId).HasColumnName("offer_id");
        revision.Property(row => row.Revision).HasColumnName("revision");
        revision.Property(row => row.CompensationMinor).HasColumnName("compensation_minor");
        revision.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3);
        revision.Property(row => row.Conditions).HasColumnName("conditions").HasMaxLength(8000);
        revision.Property(row => row.StartDate).HasColumnName("start_date");
        revision.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.TemplateVersion).HasColumnName("template_version");
        revision.HasOne<Offer>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<OfferTemplateVersion>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, Version = row.TemplateVersion })
            .OnDelete(DeleteBehavior.Restrict);

        var receipt = model.Entity<OfferDraftReceipt>();
        receipt.ToTable("offer_draft_requests");
        receipt.HasKey(row => new { row.OrganizationId, row.UserId, row.Key });
        receipt.Property(row => row.OrganizationId).HasColumnName("organization_id");
        receipt.Property(row => row.UserId).HasColumnName("user_id");
        receipt.Property(row => row.Key).HasColumnName("key");
        receipt.Property(row => row.OfferId).HasColumnName("offer_id");
        receipt.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        receipt.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        receipt.HasOne<Offer>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        receipt.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        receipt.HasIndex(row => new { row.OrganizationId, row.ExpiresAt });
    }
}
