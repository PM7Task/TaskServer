using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Application.Vacancies;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VacancyContentRequest(
    [Required(AllowEmptyStrings = true), StringLength(12000)] string Description,
    [Required, MaxLength(50)] string[] Requirements,
    [Required, MaxLength(50)] string[] Responsibilities,
    [Required, MaxLength(50)] string[] Criteria,
    [Range(0, long.MaxValue)] long? SalaryMinMinor = null,
    [Range(0, long.MaxValue)] long? SalaryMaxMinor = null,
    [StringLength(3, MinimumLength = 3), RegularExpression("^[A-Z]{3}$")] string? Currency = null) : IValidatableObject
{
    public VacancyContent ToContent() => new(Description, Requirements, Responsibilities, Criteria, SalaryMinMinor, SalaryMaxMinor, Currency);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (new[] { Requirements, Responsibilities, Criteria }.Where(list => list is not null).SelectMany(list => list)
            .Any(item => string.IsNullOrWhiteSpace(item) || item.Length > 1000 || item.Contains('\0')))
        {
            yield return new ValidationResult("List entries must contain between 1 and 1000 characters.",
                [nameof(Requirements), nameof(Responsibilities), nameof(Criteria)]);
        }

        var hasSalary = SalaryMinMinor.HasValue || SalaryMaxMinor.HasValue;
        if (Description?.Contains('\0') == true)
        {
            yield return new ValidationResult("Description contains an invalid character.", [nameof(Description)]);
        }

        if (SalaryMinMinor > SalaryMaxMinor || hasSalary != (Currency is not null) || Currency == "")
        {
            yield return new ValidationResult("A salary range requires a currency and must be in ascending order.",
                [nameof(SalaryMinMinor), nameof(SalaryMaxMinor), nameof(Currency)]);
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateVacancyRequest(
    [property: JsonRequired] Guid HiringManagerMembershipId,
    [StringLength(200), RegularExpression(@"[^\x00]+")] string? Title = null,
    [StringLength(160), RegularExpression(@"[^\x00]+")] string? Location = null,
    EmploymentType? EmploymentType = null,
    VacancyContentRequest? Content = null,
    Guid? DepartmentId = null,
    VacancyTemplateReference? Template = null) : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Template is null && (string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Location)
            || EmploymentType is null || Content is null))
        {
            yield return new ValidationResult("Provide title, location, employmentType and content, or select a template.");
        }

        if (Template is not null && (Title is not null || Location is not null || EmploymentType is not null || Content is not null))
        {
            yield return new ValidationResult("Create the draft from the template before editing its content.", [nameof(Template)]);
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviseVacancyRequest([Range(1, int.MaxValue)] int Version,
    [StringLength(200), RegularExpression(@"[^\x00]*[^\s\x00][^\x00]*")] string? Title = null,
    [StringLength(160), RegularExpression(@"[^\x00]*[^\s\x00][^\x00]*")] string? Location = null,
    EmploymentType? EmploymentType = null, VacancyContentRequest? Content = null, Guid? HiringManagerMembershipId = null,
    Guid? RecruiterMembershipId = null)
{
    [JsonIgnore]
    public bool HasContentChanges => Title is not null || Location is not null || EmploymentType is not null || Content is not null
        || HiringManagerMembershipId is not null;
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VacancyVersionRequest([Range(1, int.MaxValue)] int Version);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RejectVacancyApprovalRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(Vacancy.MaxApprovalRejectionReasonLength), RegularExpression(@"[^\x00]+")] string Reason);

public enum VacancyAction { Submit, Approve, RejectApproval, Publish, Pause, Reopen, Close, Archive }

public sealed record StaffVacancyQuery(PageRequest Page, string? Search, VacancyStatus? Status, PublicVacancySort Sort);
public sealed record StaffVacancySummary(Guid Id, string Title, string CompanyName, string Location, EmploymentType EmploymentType,
    long? SalaryMinMinor, long? SalaryMaxMinor, string? Currency, VacancyStatus Status, int Version, DateTimeOffset UpdatedAt,
    Guid? DepartmentId);
public sealed record StaffVacancyDetail(Guid Id, string Title, string CompanyName, string Location, EmploymentType EmploymentType,
    long? SalaryMinMinor, long? SalaryMaxMinor, string? Currency, VacancyStatus Status, int Version, DateTimeOffset UpdatedAt,
    Guid? DepartmentId, Guid[] OwnerIds, Guid? HiringManagerMembershipId, string Description, string[] Requirements, string[] Responsibilities, string[] Criteria,
    DateTimeOffset CreatedAt, DateTimeOffset? ApprovedAt, DateTimeOffset? PublishedAt, DateTimeOffset? ClosedAt,
    string? ApprovalRejectionReason, VacancyTemplateReference? Template);

public interface IStaffVacancies
{
    Task<Result<PagedResult<StaffVacancySummary>>> ListAsync(SessionActor actor, StaffVacancyQuery query, CancellationToken cancellationToken);
    Task<Result<StaffVacancyDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffVacancyDetail>> CreateAsync(SessionActor actor, CreateVacancyRequest request, CancellationToken cancellationToken);
    Task<Result<StaffVacancyDetail>> ReviseAsync(SessionActor actor, Guid id, ReviseVacancyRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> ReassignRecruiterAsync(SessionActor actor, Guid id, int version, Guid recruiterMembershipId, CancellationToken cancellationToken);
    Task<Result<StaffVacancyDetail>> ActAsync(SessionActor actor, Guid id, VacancyAction action, int version, string? reason,
        CancellationToken cancellationToken);
}
