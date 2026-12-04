using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class StaffApplications(SmartHireDbContext database) : IStaffApplications
{
    public async Task<Result<PagedResult<StaffApplicationDetail>>> ListAsync(SessionActor actor, StaffApplicationQuery query,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<StaffApplicationDetail>>.Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        if (query.VacancyId is Guid vacancyId)
        {
            vacancies = vacancies.Where(row => row.Id == vacancyId);
            if (!await vacancies.AnyAsync(cancellationToken))
            {
                return new Result<PagedResult<StaffApplicationDetail>>.Failure("not_found");
            }
        }

        var rows = StaffDetails(ForVacancies(vacancies));
        if (query.Stage is ApplicationStage stage)
        {
            rows = rows.Where(row => row.Application.CanonicalStage == stage);
        }

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            rows = rows.Where(row => EF.Functions.ILike(row.Application.VacancyTitle, pattern, "\\")
                || EF.Functions.ILike(row.DisplayName, pattern, "\\"));
        }

        var ordered = query.OldestFirst ? rows.OrderBy(row => row.Application.UpdatedAt) : rows.OrderByDescending(row => row.Application.UpdatedAt);
        var result = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Application.Id), query.Page, cancellationToken);
        return new Result<PagedResult<StaffApplicationDetail>>.Success(new(result.Items.Select(ToDetail).ToArray(), result.Page, result.PageSize,
            result.Total));
    }

    public async Task<Result<StaffApplicationDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<StaffApplicationDetail>.Failure("forbidden");
        }

        var result = await StaffDetails(ForVacancies(database.VacanciesVisibleTo(actor)).Where(row => row.Id == id))
            .SingleOrDefaultAsync(cancellationToken);
        return result is null ? new Result<StaffApplicationDetail>.Failure("not_found") : new Result<StaffApplicationDetail>.Success(ToDetail(result));
    }

    public Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken) => actor.CanReadVacancies()
            ? database.ReadApplicationTimelineAsync(ForVacancies(database.VacanciesVisibleTo(actor)), id, page, cancellationToken)
            : Task.FromResult<Result<PagedResult<CandidateApplicationEvent>>>(new Result<PagedResult<CandidateApplicationEvent>>.Failure("forbidden"));

    private IQueryable<CandidateApplication> ForVacancies(IQueryable<Vacancy> vacancies) =>
        database.Set<CandidateApplication>().AsNoTracking()
            .Where(row => vacancies.Any(vacancy => vacancy.Id == row.VacancyId && vacancy.OrganizationId == row.OrganizationId));

    private IQueryable<StaffRow> StaffDetails(IQueryable<CandidateApplication> rows) =>
        from application in rows
        join candidate in database.Set<RecruitingCandidate>().AsNoTracking() on new { application.OrganizationId, Id = application.CandidateId }
            equals new { candidate.OrganizationId, candidate.Id }
        join account in database.Users.AsNoTracking() on candidate.UserId equals (Guid?)account.Id into accounts
        from account in accounts.DefaultIfEmpty()
        select new StaffRow { Application = application, DisplayName = account == null ? candidate.DisplayName : account.DisplayName };

    private static StaffApplicationDetail ToDetail(StaffRow row)
    {
        var application = row.Application;
        return new(application.Id, application.VacancyId, application.VacancyTitle, application.CandidateId, row.DisplayName,
            application.PublicationId, application.StageId, application.CanonicalStage, application.StatusReason, application.Version,
            application.CreatedAt, application.UpdatedAt, []);
    }

    private sealed class StaffRow
    {
        public required CandidateApplication Application { get; init; }
        public required string DisplayName { get; init; }
    }
}
