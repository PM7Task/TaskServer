namespace SmartHire.Domain.Organizations;

public sealed class Department
{
    public const int MaxNameLength = 160;

    private Department() { }

    public Department(Guid id, Guid organizationId, string name, Guid? parentId, DateTimeOffset now)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty)
        {
            throw new ArgumentException("A department and its organization need identifiers.");
        }

        Id = id;
        OrganizationId = organizationId;
        Name = NormalizeName(name);
        SetParent(parentId);
        CreatedAt = now.ToUniversalTime();
        UpdatedAt = CreatedAt;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public int Version { get; private set; }

    public void Update(string name, Guid? parentId, DateTimeOffset now)
    {
        var normalized = NormalizeName(name);
        if (string.Equals(Name, normalized, StringComparison.Ordinal) && ParentId == parentId)
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        var version = checked(Version + 1);
        SetParent(parentId);
        Name = normalized;
        UpdatedAt = now.ToUniversalTime();
        Version = version;
    }

    private void SetParent(Guid? parentId)
    {
        if (parentId == Id || parentId == Guid.Empty)
        {
            throw new ArgumentException("Invalid department parent.", nameof(parentId));
        }

        ParentId = parentId;
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalized = name.Trim();
        if (normalized.Length > MaxNameLength)
        {
            throw new ArgumentException("Department name is too long.", nameof(name));
        }

        return normalized;
    }
}
