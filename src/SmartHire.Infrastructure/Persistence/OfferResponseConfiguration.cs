using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredOfferResponse(Guid OrganizationId, Guid OfferId, int Revision, int Version, OfferDecision Decision,
    DateTimeOffset RespondedAt, string? Reason)
{
    public DateTimeOffset? NotifiedAt { get; set; }
}

internal sealed record StoredOfferResponseRequest(Guid OrganizationId, Guid UserId, Guid Key, Guid OfferId, string RequestHash, DateTimeOffset ExpiresAt);

internal static class OfferResponseConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var response = model.Entity<StoredOfferResponse>();
        response.ToTable("offer_responses", table => table.HasCheckConstraint("ck_offer_response", """
            version > revision AND decision IN ('Accept', 'Decline')
                AND (decision <> 'Decline' OR (reason IS NOT NULL AND btrim(reason) <> ''))
            """));
        response.HasKey(row => new { row.OrganizationId, row.OfferId });
        response.Property(row => row.OrganizationId).HasColumnName("organization_id");
        response.Property(row => row.OfferId).HasColumnName("offer_id");
        response.Property(row => row.Revision).HasColumnName("revision");
        response.Property(row => row.Version).HasColumnName("version");
        response.Property(row => row.Decision).HasColumnName("decision").HasConversion<string>().HasMaxLength(16);
        response.Property(row => row.RespondedAt).HasColumnName("responded_at");
        response.Property(row => row.Reason).HasColumnName("reason").HasMaxLength(1000);
        response.Property(row => row.NotifiedAt).HasColumnName("notified_at");
        response.HasOne<StoredOfferDelivery>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId, row.Revision })
            .OnDelete(DeleteBehavior.Restrict);
        response.HasIndex(row => new { row.RespondedAt, row.OfferId }).HasFilter("notified_at IS NULL");

        var request = model.Entity<StoredOfferResponseRequest>();
        request.ToTable("offer_response_requests");
        request.HasKey(row => new { row.OrganizationId, row.UserId, row.Key });
        request.Property(row => row.OrganizationId).HasColumnName("organization_id");
        request.Property(row => row.UserId).HasColumnName("user_id");
        request.Property(row => row.Key).HasColumnName("key");
        request.Property(row => row.OfferId).HasColumnName("offer_id");
        request.Property(row => row.RequestHash).HasColumnName("request_hash").HasMaxLength(64);
        request.Property(row => row.ExpiresAt).HasColumnName("expires_at");
        request.HasOne<StoredOfferResponse>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId })
            .OnDelete(DeleteBehavior.Restrict);
        request.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        request.HasIndex(row => new { row.OrganizationId, row.ExpiresAt });

        var onboarding = model.Entity<Onboarding>();
        onboarding.ToTable("onboardings", table =>
        {
            table.HasCheckConstraint("ck_onboarding_version", "version >= 1");
            table.HasCheckConstraint("ck_onboarding_status", "status IN ('Planned', 'InProgress', 'Ready', 'Started', 'NoShow', 'Cancelled')");
            table.HasCheckConstraint("ck_onboarding_started", """
                (status = 'Started' AND started_at IS NOT NULL AND started_at >= created_at)
                OR (status <> 'Started' AND started_at IS NULL)
                """);
            table.HasCheckConstraint("ck_onboarding_no_show", """
                (status = 'NoShow' AND no_show_at IS NOT NULL AND no_show_at >= created_at
                    AND no_show_reason IS NOT NULL AND btrim(no_show_reason) <> '')
                OR (status <> 'NoShow' AND no_show_at IS NULL AND no_show_reason IS NULL)
                """);
        });
        onboarding.HasKey(row => row.Id);
        onboarding.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        onboarding.Property(row => row.OrganizationId).HasColumnName("organization_id");
        onboarding.Property(row => row.OfferId).HasColumnName("offer_id");
        onboarding.Property(row => row.ApplicationId).HasColumnName("application_id");
        onboarding.Property(row => row.StartDate).HasColumnName("start_date");
        onboarding.Property(row => row.CreatedAt).HasColumnName("created_at");
        onboarding.Property(row => row.StartedAt).HasColumnName("started_at");
        onboarding.Property(row => row.NoShowAt).HasColumnName("no_show_at");
        onboarding.Property(row => row.NoShowReason).HasColumnName("no_show_reason").HasMaxLength(1000);
        onboarding.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        onboarding.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        onboarding.HasOne<Offer>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OfferId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id, row.ApplicationId }).OnDelete(DeleteBehavior.Restrict);
        onboarding.HasOne<StoredOfferResponse>().WithOne().HasForeignKey<Onboarding>(row => new { row.OrganizationId, row.OfferId })
            .OnDelete(DeleteBehavior.Restrict);
        onboarding.HasIndex(row => new { row.OrganizationId, row.ApplicationId }).IsUnique()
            .HasFilter("status IN ('Planned', 'InProgress', 'Ready', 'Started')");
    }
}
