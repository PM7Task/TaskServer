using SmartHire.Domain.Organizations;

namespace SmartHire.Domain.Vacancies;

public enum EmploymentType
{
    FullTime,
    PartTime,
    Contract,
    Internship,
    Temporary
}

public sealed record VacancyContent(string Description, IReadOnlyList<string> Requirements, IReadOnlyList<string> Responsibilities,
    IReadOnlyList<string> Criteria, long? SalaryMinMinor = null, long? SalaryMaxMinor = null, string? Currency = null);

public sealed class Vacancy
{
    public const int MaxApprovalRejectionReasonLength = 2000;

    private Vacancy() { }

    public Vacancy(Guid id, Guid organizationId, string title, string location, EmploymentType employmentType, DateTimeOffset now,
        VacancyContent? content = null)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(id, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(organizationId, Guid.Empty);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        if (!Enum.IsDefined(employmentType))
        {
            throw new ArgumentOutOfRangeException(nameof(employmentType));
        }

        Id = id;
        OrganizationId = organizationId;
        Title = title.Trim();
        Location = location.Trim();
        EmploymentType = employmentType;
        if (content is not null)
        {
            ValidateSalary(content);
            Description = content.Description;
            Requirements = [.. content.Requirements];
            Responsibilities = [.. content.Responsibilities];
            Criteria = [.. content.Criteria];
            SalaryMinMinor = content.SalaryMinMinor;
            SalaryMaxMinor = content.SalaryMaxMinor;
            Currency = content.Currency;
        }

        CreatedAt = now.ToUniversalTime();
        UpdatedAt = CreatedAt;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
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
    public VacancyStatus Status { get; private set; } = VacancyStatus.Draft;
    public int Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? ApprovedAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }
    public DateTimeOffset? ClosedAt { get; private set; }
    public string? ApprovalRejectionReason { get; private set; }

    public void Submit(DateTimeOffset now)
    {
        Transition(VacancyStatus.Draft, VacancyStatus.PendingApproval, now);
        ApprovalRejectionReason = null;
    }

    public void Approve(DateTimeOffset now)
    {
        Transition(VacancyStatus.PendingApproval, VacancyStatus.Approved, now);
        ApprovedAt = UpdatedAt;
    }

    public void Publish(DateTimeOffset now)
    {
        Transition(VacancyStatus.Approved, VacancyStatus.Published, now);
        PublishedAt = UpdatedAt;
    }

    public void RejectApproval(string reason, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        var trimmedReason = reason.Trim();
        if (trimmedReason.Length > MaxApprovalRejectionReasonLength)
        {
            throw new ArgumentOutOfRangeException(nameof(reason));
        }

        Transition(VacancyStatus.PendingApproval, VacancyStatus.Draft, now);
        ApprovalRejectionReason = trimmedReason;
    }

    public void Pause(DateTimeOffset now) => Transition(VacancyStatus.Published, VacancyStatus.Paused, now);

    public void Reopen(DateTimeOffset now)
    {
        if (Status == VacancyStatus.Paused)
        {
            Transition(VacancyStatus.Paused, VacancyStatus.Published, now);
            return;
        }

        Transition(VacancyStatus.Closed, VacancyStatus.PendingApproval, now);
        ClosedAt = null;
        PublishedAt = null;
        ApprovedAt = null;
    }

    public void Close(DateTimeOffset now)
    {
        var expected = Status == VacancyStatus.Paused ? VacancyStatus.Paused : VacancyStatus.Published;
        Transition(expected, VacancyStatus.Closed, now);
        ClosedAt = UpdatedAt;
    }

    public void Archive(DateTimeOffset now) => Transition(VacancyStatus.Closed, VacancyStatus.Archived, now);

    private void Transition(VacancyStatus expected, VacancyStatus next, DateTimeOffset now)
    {
        if (Status != expected)
        {
            throw new InvalidOperationException("The vacancy cannot change to the requested state.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(now, UpdatedAt);
        Version = checked(Version + 1);
        UpdatedAt = now.ToUniversalTime();
        Status = next;
    }

    private static void ValidateSalary(VacancyContent content)
    {
        var hasSalary = content.SalaryMinMinor.HasValue || content.SalaryMaxMinor.HasValue;
        if (content.SalaryMinMinor is < 0 || content.SalaryMaxMinor is < 0 || content.SalaryMinMinor > content.SalaryMaxMinor
            || hasSalary != (content.Currency is not null)
            || (content.Currency is not null && (content.Currency.Length != 3 || content.Currency.Any(c => c is < 'A' or > 'Z'))))
        {
            throw new ArgumentException("Invalid salary range or currency.", nameof(content));
        }
    }
}
