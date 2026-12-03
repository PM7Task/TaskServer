namespace SmartHire.Domain.Organizations;

public sealed class Organization
{
    public const int MaxNameLength = 200;

    private Organization() { }

    public Organization(Guid id, string name, DateTimeOffset createdAt)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("An organization requires a public identifier.", nameof(id));
        }

        Id = id;
        Name = NormalizeName(name);
        CreatedAt = createdAt.ToUniversalTime();
        UpdatedAt = CreatedAt;
        Version = 1;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public int Version { get; private set; }

    public void Rename(string name, DateTimeOffset updatedAt)
    {
        var normalizedName = NormalizeName(name);
        if (string.Equals(Name, normalizedName, StringComparison.Ordinal))
        {
            return;
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(updatedAt, UpdatedAt);
        var nextVersion = checked(Version + 1);

        Name = normalizedName;
        UpdatedAt = updatedAt.ToUniversalTime();
        Version = nextVersion;
    }

    private static string NormalizeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var normalized = name.Trim();
        if (normalized.Length > MaxNameLength)
        {
            throw new ArgumentException("The organization name is too long.", nameof(name));
        }

        return normalized;
    }
}
