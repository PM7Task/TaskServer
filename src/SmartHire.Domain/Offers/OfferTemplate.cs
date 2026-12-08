using SmartHire.Domain.Common;

namespace SmartHire.Domain.Offers;

public sealed class OfferTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public int Version { get; private set; } = 1;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public DateTimeOffset? ArchivedAt { get; private set; }

    public void Revise(DateTimeOffset now)
    {
        EnsureActive();
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        ArchivedAt = now;
        UpdatedAt = now;
    }

    private void EnsureActive()
    {
        if (ArchivedAt.HasValue)
        {
            throw new InvalidOperationException("The offer template is archived.");
        }
    }
}

public sealed class OfferTemplateVersion
{
    private OfferTemplateVersion() { }

    public OfferTemplateVersion(OfferTemplate template, string name, Money compensation, string conditions, Guid authorMembershipId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(compensation.MinorUnits);
        TemplateId = template.Id;
        OrganizationId = template.OrganizationId;
        Version = template.Version;
        Name = name.Trim();
        CompensationMinor = compensation.MinorUnits;
        Currency = compensation.Currency;
        Conditions = conditions.Trim();
        CreatedAt = template.UpdatedAt;
        AuthorMembershipId = authorMembershipId;
    }

    public Guid TemplateId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public int Version { get; private set; }
    public string Name { get; private set; } = "";
    public long CompensationMinor { get; private set; }
    public string Currency { get; private set; } = "";
    public string Conditions { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid AuthorMembershipId { get; private set; }
}
