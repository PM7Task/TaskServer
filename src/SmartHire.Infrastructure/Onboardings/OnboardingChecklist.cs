using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Onboarding;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Onboarding;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Onboardings;

internal sealed class OnboardingChecklist(SmartHireDbContext database, AuthPersistence audit, TimeProvider clock) : IOnboardingChecklist
{
    public async Task<Result<PagedResult<OnboardingTaskDetail>>> ListAsync(SessionActor actor, Guid id, PageRequest page,
        string? search, bool latestFirst, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<OnboardingTaskDetail>>.Failure("forbidden");
        }

        var scope = Visible(actor, id);
        if (!await scope.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<OnboardingTaskDetail>>.Failure("not_found");
        }

        var rows = database.Set<OnboardingTask>().AsNoTracking().Where(task => scope.Any(row =>
            row.Onboarding.Id == task.OnboardingId && row.Onboarding.OrganizationId == task.OrganizationId));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Title, pattern, "\\"));
        }

        var ordered = latestFirst ? rows.OrderByDescending(row => row.CreatedAt) : rows.OrderBy(row => row.CreatedAt);
        var projection = ordered.ThenBy(row => row.Id).Select(row => new OnboardingTaskDetail(row.Id, row.AssigneeMembershipId, row.Title,
            row.Required, row.DueDate, row.CreatedAt, row.CompletedAt, row.Version));
        return new Result<PagedResult<OnboardingTaskDetail>>.Success(await DatabasePaging.ReadAsync(projection, page, cancellationToken));
    }

    public Task<Result<OnboardingTaskDetail>> CreateAsync(SessionActor actor, Guid id, CreateOnboardingTaskRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr)
        {
            return Task.FromResult(Failure("forbidden"));
        }

        return WriteAsync(actor, id, "onboarding_task_created", async context =>
        {
            if (string.IsNullOrWhiteSpace(request.Title) || request.AssigneeMembershipId == Guid.Empty)
            {
                return Failure("invalid_input");
            }

            var vacancy = context.Vacancy;
            var assignee = request.AssigneeMembershipId;
            if (assignee != vacancy.RecruiterMembershipId && assignee != vacancy.HiringManagerMembershipId)
            {
                return Failure("invalid_assignee");
            }

            var role = assignee == vacancy.RecruiterMembershipId ? UserRole.Hr : UserRole.HiringManager;
            if (!await database.AssignmentAppliesAsync(vacancy.OrganizationId, vacancy.DepartmentId, assignee, role, cancellationToken))
            {
                return Failure("invalid_assignee");
            }

            var task = new OnboardingTask(Guid.NewGuid(), vacancy.OrganizationId, id, assignee, request.Title.Trim(), request.Required,
                request.DueDate, clock.SubmissionTime());
            database.Add(task);
            var ready = !request.Required && !await Tasks(vacancy.OrganizationId, id)
                .AnyAsync(row => row.Required && row.CompletedAt == null, cancellationToken);
            context.Onboarding.UpdateChecklist(ready);
            return Success(task);
        }, cancellationToken);
    }

    public Task<Result<OnboardingTaskDetail>> SetCompletionAsync(SessionActor actor, Guid id, Guid taskId, CompleteOnboardingTaskRequest request,
        CancellationToken cancellationToken) => WriteAsync(actor, id, "onboarding_task_completion_changed", async context =>
    {
        var tasks = Tasks(context.Onboarding.OrganizationId, id);
        var task = await tasks.SingleOrDefaultAsync(row => row.Id == taskId, cancellationToken);
        if (task is null)
        {
            return Failure("not_found");
        }

        if (actor.Role != UserRole.Hr && task.AssigneeMembershipId != actor.MembershipId)
        {
            return Failure("forbidden");
        }

        if (task.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        if (request.Completed is not bool completed)
        {
            return Failure("invalid_input");
        }

        if (completed != task.CompletedAt.HasValue)
        {
            task.SetCompletion(completed, clock.SubmissionTime());
            var ready = (!task.Required || completed) && !await tasks.AnyAsync(row =>
                row.Id != task.Id && row.Required && row.CompletedAt == null, cancellationToken);
            context.Onboarding.UpdateChecklist(ready);
        }

        return Success(task);
    }, cancellationToken);

    private async Task<Result<OnboardingTaskDetail>> WriteAsync(SessionActor actor, Guid id, string eventCode,
        Func<ChecklistContext, Task<Result<OnboardingTaskDetail>>> action, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure("forbidden");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        var context = await Visible(actor, id).AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (context is null)
        {
            return Failure("not_found");
        }

        if (!context.Onboarding.CanEditChecklist)
        {
            return Failure("invalid_transition");
        }

        var result = await action(context);
        if (result is Result<OnboardingTaskDetail>.Success && database.ChangeTracker.HasChanges())
        {
            try
            {
                await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure("version_conflict");
            }
        }

        return result;
    }

    private IQueryable<ChecklistContext> Visible(SessionActor actor, Guid id) =>
        from onboarding in database.Set<Onboarding>()
        join application in database.Set<SmartHire.Domain.Applications.CandidateApplication>()
            on new { onboarding.OrganizationId, Id = onboarding.ApplicationId } equals new { application.OrganizationId, application.Id }
        join vacancy in database.VacanciesVisibleTo(actor)
            on new { application.OrganizationId, Id = application.VacancyId } equals new { vacancy.OrganizationId, vacancy.Id }
        where onboarding.Id == id
        select new ChecklistContext { Onboarding = onboarding, Vacancy = vacancy };

    private IQueryable<OnboardingTask> Tasks(Guid organization, Guid id) =>
        database.Set<OnboardingTask>().Where(row => row.OrganizationId == organization && row.OnboardingId == id);

    private static Result<OnboardingTaskDetail> Success(OnboardingTask task) => new Result<OnboardingTaskDetail>.Success(new(task.Id,
        task.AssigneeMembershipId, task.Title, task.Required, task.DueDate, task.CreatedAt, task.CompletedAt, task.Version));

    private static Result<OnboardingTaskDetail> Failure(string code) => new Result<OnboardingTaskDetail>.Failure(code);

    private sealed class ChecklistContext
    {
        public required Onboarding Onboarding { get; init; }
        public required Vacancy Vacancy { get; init; }
    }
}
