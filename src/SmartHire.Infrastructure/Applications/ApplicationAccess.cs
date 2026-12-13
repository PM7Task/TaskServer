using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Applications;

internal static class ApplicationAccess
{
    public static IQueryable<CandidateApplication> ApplicationsForVacancies(this SmartHireDbContext database, IQueryable<Vacancy> vacancies) =>
        database.Set<CandidateApplication>().AsNoTracking()
            .Where(row => vacancies.Any(vacancy => vacancy.Id == row.VacancyId && vacancy.OrganizationId == row.OrganizationId));

    public static IQueryable<CandidateApplication> ApplicationsForCandidate(this SmartHireDbContext database, Guid userId) =>
        from application in database.Set<CandidateApplication>().AsNoTracking()
        join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
            on new { application.OrganizationId, Id = application.CandidateId } equals new { candidate.OrganizationId, candidate.Id }
        where candidate.UserId == userId
        select application;
}
