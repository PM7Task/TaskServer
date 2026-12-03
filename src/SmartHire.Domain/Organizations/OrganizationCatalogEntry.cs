namespace SmartHire.Domain.Organizations;

public abstract class OrganizationCatalogEntry
{
    public const int MaxNameLength = 200;
    public const int MaxCodeLength = 64;

    protected OrganizationCatalogEntry() { }

    protected OrganizationCatalogEntry(Guid id, Guid organizationId, string name, string? code, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(organizationId, Guid.Empty);
        Id = id;
        OrganizationId = organizationId;
        Name = NormalizeName(name);
        Code = NormalizeCode(code);
        CreatedAt = now.ToUniversalTime();
        UpdatedAt = CreatedAt;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = null!;
    public string? Code { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public void Update(string name, string? code, DateTimeOffset now)
    {
        var nextName = NormalizeName(name);
        var nextCode = NormalizeCode(code);
        if (string.Equals(Name, nextName, StringComparison.Ordinal) && string.Equals(Code, nextCode, StringComparison.Ordinal))
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        var version = checked(Version + 1);
        Name = nextName;
        Code = nextCode;
        UpdatedAt = now.ToUniversalTime();
        Version = version;
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var value = name.Trim();
        return value.Length <= MaxNameLength ? value : throw new ArgumentException("Catalog entry name is too long.", nameof(name));
    }

    private static string? NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        var value = code.Trim();
        return value.Length <= MaxCodeLength ? value : throw new ArgumentException("Catalog entry code is too long.", nameof(code));
    }
}
