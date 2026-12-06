using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class StageAssignments(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IStageAssignments
{
    public async Task<Result<StageAssignmentReceipt>> AssignAsync(SessionActor actor, Guid id, AssignApplicationStageRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Failure("forbidden");
        }

        if (request.MembershipId == Guid.Empty)
        {
            return Failure("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor).AsNoTracking();
        var application = await database.ApplicationsForVacancies(vacancies).AsTracking().SingleOrDefaultAsync(row => row.Id == id,
            cancellationToken);
        if (application is null)
        {
            return Failure("not_found");
        }

        if (application.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        if (!application.CanAssignStage || application.StageAssigneeRole is not UserRole role)
        {
            return Failure("invalid_transition");
        }

        if (request.MembershipId is Guid memberId)
        {
            var department = await vacancies.Where(row => row.Id == application.VacancyId).Select(row => row.DepartmentId).SingleAsync(cancellationToken);
            if (!await database.AssignmentAppliesAsync(organization, department, memberId, role, cancellationToken))
            {
                return Failure("invalid_assignee");
            }
        }

        var prior = application.StageAssigneeMembershipId;
        if (prior != request.MembershipId)
        {
            application.AssignStage(request.MembershipId, clock.SubmissionTime());
            database.Add(new StoredStageAssignment(organization, id, application.Version, application.StageId, actor.MembershipId!.Value,
                prior, request.MembershipId, request.Reason.Trim(), application.UpdatedAt));
            try
            {
                await audit.RecordAsync("application_stage_assignee_changed", true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure("version_conflict");
            }
        }

        return new Result<StageAssignmentReceipt>.Success(new(id, application.StageId, application.Version, role,
            application.StageAssigneeMembershipId, application.UpdatedAt));
    }

    public async Task<Result<PagedResult<StageAssignmentEvent>>> HistoryAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<StageAssignmentEvent>>.Failure("forbidden");
        }

        var visible = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor)).Where(row => row.Id == id);
        if (!await visible.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<StageAssignmentEvent>>.Failure("not_found");
        }

        var rows = database.Set<StoredStageAssignment>().AsNoTracking().Where(row => row.ApplicationId == id
            && visible.Any(application => application.Id == row.ApplicationId && application.OrganizationId == row.OrganizationId))
            .OrderBy(row => row.Version).Select(row => new StageAssignmentEvent(row.Version, row.StageId, row.ChangedByMembershipId,
                row.PreviousMembershipId, row.MembershipId, row.Reason, row.OccurredAt));
        return new Result<PagedResult<StageAssignmentEvent>>.Success(await DatabasePaging.ReadAsync(rows, page, cancellationToken));
    }

    private static Result<StageAssignmentReceipt> Failure(string code) => new Result<StageAssignmentReceipt>.Failure(code);
}
