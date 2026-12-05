using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Applications;

internal static class ApplicationAccess
{
    public static IQueryable<CandidateApplication> ApplicationsForVacancies(this SmartHireDbContext database, IQueryable<Vacancy> vacancies) =>
        database.Set<CandidateApplication>().AsNoTracking()
            .Where(row => vacancies.Any(vacancy => vacancy.Id == row.VacancyId && vacancy.OrganizationId == row.OrganizationId));
}
