using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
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

        var rows = StaffDetails(database.ApplicationsForVacancies(vacancies));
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

        var result = await StaffDetails(database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor)).Where(row => row.Id == id))
            .SingleOrDefaultAsync(cancellationToken);
        if (result is null)
        {
            return new Result<StaffApplicationDetail>.Failure("not_found");
        }

        var detail = ToDetail(result);
        if (actor.Role == UserRole.Hr)
        {
            var targets = await ApplicationTransitions.ReadTargetsAsync(database, result.Application, cancellationToken);
            detail = detail with { AllowedActions = targets.Count > 0 ? ["transition"] : [], TransitionTargets = targets };
        }

        return new Result<StaffApplicationDetail>.Success(detail);
    }

    public Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken) => actor.CanReadVacancies()
            ? database.ReadApplicationTimelineAsync(database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor)), id, page, cancellationToken)
            : Task.FromResult<Result<PagedResult<CandidateApplicationEvent>>>(new Result<PagedResult<CandidateApplicationEvent>>.Failure("forbidden"));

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
            application.CreatedAt, application.UpdatedAt, [], application.StageDueAt, application.StageAssigneeRole, application.RejectionReason);
    }

    private sealed class StaffRow
    {
        public required CandidateApplication Application { get; init; }
        public required string DisplayName { get; init; }
    }
}
