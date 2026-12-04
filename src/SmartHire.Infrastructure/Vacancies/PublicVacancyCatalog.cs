using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Vacancies;

internal sealed class PublicVacancyCatalog(SmartHireDbContext database) : IPublicVacancyCatalog
{
    public Task<PagedResult<VacancySummary>> ListAsync(PublicVacancyQuery request, CancellationToken cancellationToken)
    {
        var entries = Entries();
        if (request.Search is { Length: > 0 } search)
        {
            var pattern = ContainsPattern(search);
            entries = entries.Where(row => EF.Functions.ILike(row.Title, pattern, "\\")
                || EF.Functions.ILike(row.Organization.Name, pattern, "\\"));
        }

        if (request.Location is { Length: > 0 } location)
        {
            var pattern = ContainsPattern(location);
            entries = entries.Where(row => EF.Functions.ILike(row.Location, pattern, "\\"));
        }

        if (request.EmploymentType is EmploymentType employmentType)
        {
            entries = entries.Where(row => row.EmploymentType == employmentType);
        }

        if (request.OrganizationId is Guid organizationId)
        {
            entries = entries.Where(row => row.OrganizationId == organizationId);
        }

        var ordered = request.Sort switch
        {
            PublicVacancySort.Oldest => entries.OrderBy(row => row.UpdatedAt),
            PublicVacancySort.Title => entries.OrderBy(row => row.Title),
            PublicVacancySort.TitleDescending => entries.OrderByDescending(row => row.Title),
            _ => entries.OrderByDescending(row => row.UpdatedAt)
        };

        return DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id).Select(row => new VacancySummary(
            row.Id, row.Title, row.Organization.Name, row.Location, row.EmploymentType,
            row.SalaryMinMinor, row.SalaryMaxMinor, row.Currency, row.Status, row.Version,
            row.UpdatedAt)), request.Page, cancellationToken);
    }

    public Task<VacancyDetail?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Entries().Where(row => row.Id == id).Select(row => new VacancyDetail(
            row.Id, row.Title, row.Organization.Name, row.Location, row.EmploymentType,
            row.SalaryMinMinor, row.SalaryMaxMinor, row.Currency, row.Status, row.Version,
            row.UpdatedAt, row.Description, row.Requirements, row.Responsibilities, row.Criteria))
            .SingleOrDefaultAsync(cancellationToken);

    private IQueryable<Vacancy> Entries() => database.Set<Vacancy>().AsNoTracking()
        .Where(row => row.Status == VacancyStatus.Published && row.ApprovedAt != null && row.PublishedAt != null);

    internal static string ContainsPattern(string value) =>
        "%" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
