using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal static class RecruitingCandidateAccess
{
    public static bool CanReadCandidates(this SessionActor actor) => actor.Role == UserRole.Hr && actor.CanReadVacancies();

    public static IQueryable<RecruitingCandidate> CandidatesInScope(this SmartHireDbContext database, SessionActor actor,
        IQueryable<Vacancy> vacancies, IQueryable<CandidateApplication> applications, bool includeIntake = true) =>
        database.Set<RecruitingCandidate>().AsNoTracking().Where(row => row.OrganizationId == actor.OrganizationId && row.MergedIntoCandidateId == null
            && (applications.Any(application => application.CandidateId == row.Id && application.OrganizationId == row.OrganizationId)
                || includeIntake && vacancies.Any(vacancy => vacancy.Id == row.IntakeVacancyId)));
}
