namespace SmartHire.Domain.Organizations;

public sealed class LegalEntity : OrganizationCatalogEntry
{
    private LegalEntity() { }

    public LegalEntity(Guid id, Guid organizationId, string name, string? code, DateTimeOffset now)
        : base(id, organizationId, name, code, now) { }
}
