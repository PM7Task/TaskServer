namespace SmartHire.Domain.Organizations;

public sealed class Brand : OrganizationCatalogEntry
{
    private Brand() { }

    public Brand(Guid id, Guid organizationId, string name, string? code, DateTimeOffset now)
        : base(id, organizationId, name, code, now) { }
}
