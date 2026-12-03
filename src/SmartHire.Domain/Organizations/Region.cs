namespace SmartHire.Domain.Organizations;

public sealed class Region : OrganizationCatalogEntry
{
    private Region() { }

    public Region(Guid id, Guid organizationId, string name, string? code, DateTimeOffset now)
        : base(id, organizationId, name, code, now) { }
}
