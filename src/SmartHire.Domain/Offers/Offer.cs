using SmartHire.Domain.Common;

namespace SmartHire.Domain.Offers;

public enum OfferApprovalAction { Submitted, Approved, Rejected }
public enum OfferDecision { Accept, Decline }

public sealed class Offer(Guid id, Guid organizationId, Guid applicationId, DateTimeOffset createdAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid ApplicationId { get; private set; } = applicationId;
    public OfferStatus Status { get; private set; } = OfferStatus.Draft;
    public int Version { get; private set; } = 1;
    public int Revision { get; private set; } = 1;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public DateTimeOffset UpdatedAt { get; private set; } = createdAt;
    public string? WithdrawalReason { get; private set; }

    public void ReviseDraft(DateTimeOffset now)
    {
        if (Status != OfferStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft can be edited.");
        }

        StartRevision(now);
    }

    public bool CanRevise(DateTimeOffset? expiresAt, DateTimeOffset now) =>
        StatusAt(expiresAt, now) is OfferStatus.Approved or OfferStatus.Sent;

    public void Revise(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (!CanRevise(expiresAt, now))
        {
            throw new InvalidOperationException("Only an approved or current sent offer can be revised.");
        }

        Status = OfferStatus.Draft;
        StartRevision(now);
    }

    public bool CanWithdraw(DateTimeOffset? expiresAt, DateTimeOffset now) =>
        StatusAt(expiresAt, now) is OfferStatus.Draft or OfferStatus.PendingApproval or OfferStatus.Approved or OfferStatus.Sent;

    public void Withdraw(string reason, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (!CanWithdraw(expiresAt, now) || string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("Only an open offer can be withdrawn with a reason.");
        }

        Status = OfferStatus.Withdrawn;
        WithdrawalReason = reason;
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    private void StartRevision(DateTimeOffset now)
    {
        Version = checked(Version + 1);
        Revision = checked(Revision + 1);
        UpdatedAt = now;
    }

    public bool CanApplyApproval(OfferApprovalAction action) => action switch
    {
        OfferApprovalAction.Submitted => Status == OfferStatus.Draft,
        OfferApprovalAction.Approved or OfferApprovalAction.Rejected => Status == OfferStatus.PendingApproval,
        _ => false
    };

    public void ApplyApproval(OfferApprovalAction action, DateTimeOffset now)
    {
        if (!CanApplyApproval(action))
        {
            throw new InvalidOperationException("The approval action is unavailable in the current offer status.");
        }

        Status = action switch
        {
            OfferApprovalAction.Submitted => OfferStatus.PendingApproval,
            OfferApprovalAction.Approved => OfferStatus.Approved,
            _ => OfferStatus.Draft
        };
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public OfferStatus StatusAt(DateTimeOffset? expiresAt, DateTimeOffset now) =>
        Status == OfferStatus.Sent && expiresAt <= now ? OfferStatus.Expired : Status;

    public void Send(DateTimeOffset now)
    {
        if (Status != OfferStatus.Approved)
        {
            throw new InvalidOperationException("Only an approved offer can be sent.");
        }

        Status = OfferStatus.Sent;
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public void Expire(DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (Status != OfferStatus.Sent || StatusAt(expiresAt, now) != OfferStatus.Expired)
        {
            throw new InvalidOperationException("Only a sent offer past its deadline can expire.");
        }

        Status = OfferStatus.Expired;
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public void Respond(OfferDecision decision, DateTimeOffset? expiresAt, DateTimeOffset now)
    {
        if (StatusAt(expiresAt, now) != OfferStatus.Sent)
        {
            throw new InvalidOperationException("Only a current, unexpired offer can receive a response.");
        }

        Status = decision switch
        {
            OfferDecision.Accept => OfferStatus.Accepted,
            OfferDecision.Decline => OfferStatus.Declined,
            _ => throw new ArgumentOutOfRangeException(nameof(decision))
        };
        Version = checked(Version + 1);
        UpdatedAt = now;
    }
}

public sealed class OfferRevision
{
    private OfferRevision() { }

    public OfferRevision(Offer offer, Money compensation, string conditions, DateOnly startDate, DateTimeOffset? expiresAt, Guid authorMembershipId,
        Guid? templateId, int? templateVersion)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(compensation.MinorUnits);
        OrganizationId = offer.OrganizationId;
        OfferId = offer.Id;
        Revision = offer.Revision;
        CompensationMinor = compensation.MinorUnits;
        Currency = compensation.Currency;
        Conditions = conditions.Trim();
        StartDate = startDate;
        ExpiresAt = expiresAt;
        AuthorMembershipId = authorMembershipId;
        CreatedAt = offer.UpdatedAt;
        TemplateId = templateId;
        TemplateVersion = templateVersion;
    }

    public Guid OrganizationId { get; private set; }
    public Guid OfferId { get; private set; }
    public int Revision { get; private set; }
    public long CompensationMinor { get; private set; }
    public string Currency { get; private set; } = "";
    public string Conditions { get; private set; } = "";
    public DateOnly StartDate { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public Guid AuthorMembershipId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid? TemplateId { get; private set; }
    public int? TemplateVersion { get; private set; }
}
