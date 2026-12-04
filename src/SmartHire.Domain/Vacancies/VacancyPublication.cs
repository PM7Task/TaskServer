namespace SmartHire.Domain.Vacancies;

public sealed class VacancySource(Guid id, Guid organizationId, string code)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public string Code { get; private set; } = code;
}

public sealed class VacancyPublication
{
    private VacancyPublication() { }

    public VacancyPublication(Guid id, Guid organizationId, Guid vacancyId, VacancySource source, string url,
        long? costMinor, string? currency, Guid actor, DateTimeOffset now)
    {
        Id = id;
        OrganizationId = organizationId;
        VacancyId = vacancyId;
        Source = source;
        SourceId = source.Id;
        Url = url;
        CostMinor = costMinor;
        Currency = currency;
        UpdatedByMembershipId = actor;
        PublishedAt = UpdatedAt = now;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid VacancyId { get; private set; }
    public Guid SourceId { get; private set; }
    public VacancySource Source { get; private set; } = null!;
    public string Url { get; private set; } = "";
    public long? CostMinor { get; private set; }
    public string? Currency { get; private set; }
    public Guid UpdatedByMembershipId { get; private set; }
    public DateTimeOffset PublishedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public int Version { get; private set; }

    public void Revise(string? url, bool replaceCost, long? costMinor, string? currency, bool end, Guid actor, DateTimeOffset now)
    {
        if (EndedAt.HasValue)
        {
            throw new InvalidOperationException("An ended publication is read-only.");
        }

        Url = url ?? Url;
        if (replaceCost)
        {
            CostMinor = costMinor;
            Currency = currency;
        }

        if (end)
        {
            EndedAt = now;
        }

        UpdatedByMembershipId = actor;
        UpdatedAt = now;
        Version = checked(Version + 1);
    }
}
