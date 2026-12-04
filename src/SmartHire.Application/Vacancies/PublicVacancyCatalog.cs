using SmartHire.Application.Common;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Application.Vacancies;

public enum PublicVacancySort
{
    Recent,
    Oldest,
    Title,
    TitleDescending
}

public sealed record PublicVacancyQuery(PageRequest Page, string? Search, string? Location, EmploymentType? EmploymentType,
    Guid? OrganizationId, PublicVacancySort Sort);

public sealed record VacancySummary(Guid Id, string Title, string CompanyName, string Location, EmploymentType EmploymentType,
    long? SalaryMinMinor, long? SalaryMaxMinor, string? Currency, VacancyStatus Status, int Version, DateTimeOffset UpdatedAt);

public sealed record VacancyDetail(Guid Id, string Title, string CompanyName, string Location, EmploymentType EmploymentType,
    long? SalaryMinMinor, long? SalaryMaxMinor, string? Currency, VacancyStatus Status, int Version, DateTimeOffset UpdatedAt,
    string Description, IReadOnlyList<string> Requirements, IReadOnlyList<string> Responsibilities, IReadOnlyList<string> Criteria);

public interface IPublicVacancyCatalog
{
    Task<PagedResult<VacancySummary>> ListAsync(PublicVacancyQuery request, CancellationToken cancellationToken);
    Task<VacancyDetail?> GetAsync(Guid id, CancellationToken cancellationToken);
}
