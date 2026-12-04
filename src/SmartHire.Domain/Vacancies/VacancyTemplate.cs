namespace SmartHire.Domain.Vacancies;

public sealed class VacancyTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public int Version { get; private set; } = 1;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public DateTimeOffset? ArchivedAt { get; private set; }

    public void AddRevision(DateTimeOffset now)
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
            throw new InvalidOperationException("The vacancy template is archived.");
        }
    }
}

public sealed class VacancyTemplateVersion
{
    private VacancyTemplateVersion() { }

    public VacancyTemplateVersion(VacancyTemplate template, string name, string title, string location, EmploymentType employmentType,
        VacancyContent content, Guid authorMembershipId)
    {
        TemplateId = template.Id;
        OrganizationId = template.OrganizationId;
        Version = template.Version;
        Name = name.Trim();
        Title = title.Trim();
        Location = location.Trim();
        EmploymentType = employmentType;
        Description = content.Description;
        Requirements = [.. content.Requirements];
        Responsibilities = [.. content.Responsibilities];
        Criteria = [.. content.Criteria];
        SalaryMinMinor = content.SalaryMinMinor;
        SalaryMaxMinor = content.SalaryMaxMinor;
        Currency = content.Currency;
        CreatedAt = template.UpdatedAt;
        AuthorMembershipId = authorMembershipId;
    }

    public Guid TemplateId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public int Version { get; private set; }
    public string Name { get; private set; } = "";
    public string Title { get; private set; } = "";
    public string Location { get; private set; } = "";
    public EmploymentType EmploymentType { get; private set; }
    public string Description { get; private set; } = "";
    public string[] Requirements { get; private set; } = [];
    public string[] Responsibilities { get; private set; } = [];
    public string[] Criteria { get; private set; } = [];
    public long? SalaryMinMinor { get; private set; }
    public long? SalaryMaxMinor { get; private set; }
    public string? Currency { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public Guid AuthorMembershipId { get; private set; }

    public VacancyContent GetContent() => new(Description, Requirements, Responsibilities, Criteria, SalaryMinMinor, SalaryMaxMinor, Currency);
}
