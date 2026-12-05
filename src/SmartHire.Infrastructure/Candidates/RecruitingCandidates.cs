using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal sealed class RecruitingCandidates(SmartHireDbContext database) : IRecruitingCandidates
{
    public async Task<Result<PagedResult<RecruitingCandidateCard>>> ListAsync(SessionActor actor, RecruitingCandidateQuery query,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<RecruitingCandidateCard>>.Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        var applications = database.ApplicationsForVacancies(vacancies);
        var filteredVacancies = vacancies;
        if (query.VacancyId is Guid vacancyId)
        {
            filteredVacancies = vacancies.Where(row => row.Id == vacancyId);
            if (!await filteredVacancies.AnyAsync(cancellationToken))
            {
                return new Result<PagedResult<RecruitingCandidateCard>>.Failure("not_found");
            }
        }

        var matchingApplications = database.ApplicationsForVacancies(filteredVacancies);
        if (query.Stage is ApplicationStage stage)
        {
            matchingApplications = matchingApplications.Where(row => row.CanonicalStage == stage);
        }

        var candidates = CandidatesInScope(actor, filteredVacancies, matchingApplications, includeIntake: query.Stage is null);
        if (query.Origin is CandidateOrigin origin)
        {
            var linked = origin == CandidateOrigin.SelfApplied;
            candidates = candidates.Where(row => (row.UserId != null) == linked);
        }

        var entries = Names(candidates);
        if (query.Search is { Length: > 0 } search)
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            entries = entries.Where(row => EF.Functions.ILike(row.DisplayName, pattern, "\\"));
        }

        var ordered = query.Sort switch
        {
            CandidateSort.Oldest => entries.OrderBy(row => row.Candidate.CreatedAt),
            CandidateSort.Name => entries.OrderBy(row => row.DisplayName),
            CandidateSort.NameDescending => entries.OrderByDescending(row => row.DisplayName),
            _ => entries.OrderByDescending(row => row.Candidate.CreatedAt)
        };
        var result = await DatabasePaging.ReadAsync(Cards(ordered.ThenBy(row => row.Candidate.Id), applications), query.Page, cancellationToken);
        return new Result<PagedResult<RecruitingCandidateCard>>.Success(result);
    }

    public async Task<Result<RecruitingCandidateCard>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<RecruitingCandidateCard>.Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        var applications = database.ApplicationsForVacancies(vacancies);
        var candidates = CandidatesInScope(actor, vacancies, applications).Where(row => row.Id == id);
        var result = await Cards(Names(candidates), applications).SingleOrDefaultAsync(cancellationToken);
        return result is null ? new Result<RecruitingCandidateCard>.Failure("not_found") : new Result<RecruitingCandidateCard>.Success(result);
    }

    public async Task<Result<PagedResult<RecruitingCandidateTimelineEntry>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<RecruitingCandidateTimelineEntry>>.Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        var applications = database.ApplicationsForVacancies(vacancies).Where(row => row.CandidateId == id);
        if (!await CandidatesInScope(actor, vacancies, applications).AnyAsync(row => row.Id == id, cancellationToken))
        {
            return new Result<PagedResult<RecruitingCandidateTimelineEntry>>.Failure("not_found");
        }

        var entries = from application in applications
                      join history in database.Set<StoredApplicationEvent>().AsNoTracking() on application.Id equals history.ApplicationId
                      orderby history.OccurredAt descending, application.Id, history.Version descending
                      select new RecruitingCandidateTimelineEntry(application.Id, application.VacancyId, application.VacancyTitle,
                          history.Version, history.StageId, history.CanonicalStage, history.StatusReason, history.OccurredAt);
        return new Result<PagedResult<RecruitingCandidateTimelineEntry>>.Success(await DatabasePaging.ReadAsync(entries, page, cancellationToken));
    }

    private IQueryable<RecruitingCandidate> CandidatesInScope(SessionActor actor, IQueryable<Vacancy> vacancies,
        IQueryable<CandidateApplication> applications, bool includeIntake = true) => database.Set<RecruitingCandidate>().AsNoTracking()
        .Where(row => row.OrganizationId == actor.OrganizationId && (applications.Any(application => application.CandidateId == row.Id
            && application.OrganizationId == row.OrganizationId) || includeIntake && vacancies.Any(vacancy => vacancy.Id == row.IntakeVacancyId)));

    private IQueryable<CandidateName> Names(IQueryable<RecruitingCandidate> candidates) =>
        from candidate in candidates
        join user in database.Users.AsNoTracking() on candidate.UserId equals (Guid?)user.Id into accounts
        from account in accounts.DefaultIfEmpty()
        select new CandidateName { Candidate = candidate, DisplayName = account == null ? candidate.DisplayName : account.DisplayName };

    private static IQueryable<RecruitingCandidateCard> Cards(IQueryable<CandidateName> names, IQueryable<CandidateApplication> applications) =>
        names.Select(row => new RecruitingCandidateCard(row.Candidate.Id, row.DisplayName,
            row.Candidate.UserId.HasValue ? CandidateOrigin.SelfApplied : CandidateOrigin.StaffIntake, row.Candidate.CreatedAt,
            applications.LongCount(application => application.CandidateId == row.Candidate.Id && application.OrganizationId == row.Candidate.OrganizationId),
            applications.Where(application => application.CandidateId == row.Candidate.Id && application.OrganizationId == row.Candidate.OrganizationId)
                .Max(application => (DateTimeOffset?)application.UpdatedAt)));

    private static bool CanRead(SessionActor actor) => actor.Role == UserRole.Hr && actor.CanReadVacancies();

    private sealed class CandidateName
    {
        public required RecruitingCandidate Candidate { get; init; }
        public required string DisplayName { get; init; }
    }
}
