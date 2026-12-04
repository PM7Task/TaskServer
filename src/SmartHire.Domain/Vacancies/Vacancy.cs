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
            SetContent(content);
        }

        CreatedAt = now.ToUniversalTime();
        UpdatedAt = CreatedAt;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid? TemplateId { get; private set; }
    public int? TemplateVersion { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public Guid? RecruiterMembershipId { get; private set; }
    public Guid? HiringManagerMembershipId { get; private set; }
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

    public static Vacancy FromTemplate(Guid id, VacancyTemplateVersion template, DateTimeOffset now) =>
        new(id, template.OrganizationId, template.Title, template.Location, template.EmploymentType, now, template.GetContent())
        {
            TemplateId = template.TemplateId,
            TemplateVersion = template.Version
        };

    public void SetInitialAssignments(Guid? departmentId, Guid recruiterMembershipId, Guid hiringManagerMembershipId)
    {
        if (Status != VacancyStatus.Draft || RecruiterMembershipId.HasValue)
        {
            throw new InvalidOperationException("The vacancy already has its initial assignments.");
        }

        ArgumentOutOfRangeException.ThrowIfEqual(recruiterMembershipId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(hiringManagerMembershipId, Guid.Empty);
        DepartmentId = departmentId;
        RecruiterMembershipId = recruiterMembershipId;
        HiringManagerMembershipId = hiringManagerMembershipId;
    }

    public void Revise(string title, string location, EmploymentType employmentType, VacancyContent content,
        Guid hiringManagerMembershipId, DateTimeOffset now)
    {
        if (!CanRevise)
        {
            throw new InvalidOperationException("The vacancy cannot be revised in its current state.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(location);
        ArgumentOutOfRangeException.ThrowIfEqual(hiringManagerMembershipId, Guid.Empty);
        if (!Enum.IsDefined(employmentType))
        {
            throw new ArgumentOutOfRangeException(nameof(employmentType));
        }

        ValidateSalary(content);
        var next = Status == VacancyStatus.Approved ? VacancyStatus.PendingApproval : Status;
        Transition(Status, next, now);
        if (next == VacancyStatus.PendingApproval)
        {
            ApprovedAt = null;
            ApprovalRejectionReason = null;
        }

        Title = title.Trim();
        Location = location.Trim();
        EmploymentType = employmentType;
        SetContent(content);
        HiringManagerMembershipId = hiringManagerMembershipId;
    }

    public bool CanRevise => Status is VacancyStatus.Draft or VacancyStatus.PendingApproval or VacancyStatus.Approved or VacancyStatus.Closed;

    public bool ReassignRecruiter(Guid recruiterMembershipId, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(recruiterMembershipId, Guid.Empty);
        if (Status == VacancyStatus.Archived || RecruiterMembershipId is null || HiringManagerMembershipId is null)
        {
            throw new InvalidOperationException("The vacancy cannot be reassigned.");
        }

        if (RecruiterMembershipId == recruiterMembershipId)
        {
            return false;
        }

        Transition(Status, Status, now);
        RecruiterMembershipId = recruiterMembershipId;
        return true;
    }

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

    private void SetContent(VacancyContent content)
    {
        Description = content.Description;
        Requirements = [.. content.Requirements];
        Responsibilities = [.. content.Responsibilities];
        Criteria = [.. content.Criteria];
        SalaryMinMinor = content.SalaryMinMinor;
        SalaryMaxMinor = content.SalaryMaxMinor;
        Currency = content.Currency;
    }
}
