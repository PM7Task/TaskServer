using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Vacancies;

internal sealed class StaffVacancies(SmartHireDbContext database, TimeProvider clock) : IStaffVacancies
{
    public async Task<Result<PagedResult<StaffVacancySummary>>> ListAsync(SessionActor actor, StaffVacancyQuery query,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<StaffVacancySummary>>.Failure("forbidden");
        }

        var entries = VisibleTo(actor).AsNoTracking();
        if (query.Search is { Length: > 0 } search)
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            entries = entries.Where(row => EF.Functions.ILike(row.Title, pattern, "\\"));
        }

        if (query.Status is VacancyStatus status)
        {
            entries = entries.Where(row => row.Status == status);
        }

        var ordered = query.Sort switch
        {
            PublicVacancySort.Oldest => entries.OrderBy(row => row.UpdatedAt),
            PublicVacancySort.Title => entries.OrderBy(row => row.Title),
            PublicVacancySort.TitleDescending => entries.OrderByDescending(row => row.Title),
            _ => entries.OrderByDescending(row => row.UpdatedAt)
        };
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id).Select(row => new StaffVacancySummary(
            row.Id, row.Title, row.Organization.Name, row.Location, row.EmploymentType, row.SalaryMinMinor, row.SalaryMaxMinor,
            row.Currency, row.Status, row.Version, row.UpdatedAt, row.DepartmentId)), query.Page, cancellationToken);
        return new Result<PagedResult<StaffVacancySummary>>.Success(page);
    }

    public async Task<Result<StaffVacancyDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        var row = await VisibleTo(actor).AsNoTracking().Include(row => row.Organization)
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return row is null ? new Result<StaffVacancyDetail>.Failure("not_found") : Success(row, row.Organization.Name);
    }

    public async Task<Result<StaffVacancyDetail>> CreateAsync(SessionActor actor, CreateVacancyRequest request,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Hr)
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var organizationId = actor.OrganizationId!.Value;
        var organization = await database.LockOrganizationAsync(organizationId, cancellationToken);
        if (organization is null || !await MembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        var departmentId = request.DepartmentId ?? actor.DepartmentId;
        if (departmentId.HasValue && !await database.DepartmentsInScope(organizationId, actor.DepartmentId)
            .AnyAsync(row => row.Id == departmentId, cancellationToken))
        {
            return new Result<StaffVacancyDetail>.Failure("invalid_department");
        }

        if (!await ManagerAppliesAsync(organizationId, departmentId, request.HiringManagerMembershipId, cancellationToken))
        {
            return new Result<StaffVacancyDetail>.Failure("invalid_hiring_manager");
        }

        var vacancy = new Vacancy(Guid.NewGuid(), organizationId, request.Title, request.Location, request.EmploymentType!.Value,
            clock.GetUtcNow(), request.Content.ToContent());
        vacancy.SetInitialAssignments(departmentId, actor.MembershipId!.Value, request.HiringManagerMembershipId);
        database.Add(vacancy);
        var result = await SaveAsync(vacancy, organization.Name, actor, "create", null, cancellationToken);
        if (result is Result<StaffVacancyDetail>.Success)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public Task<Result<StaffVacancyDetail>> ReviseAsync(SessionActor actor, Guid id, ReviseVacancyRequest request,
        CancellationToken cancellationToken) => ChangeAsync(actor, id, UserRole.Hr, request.Version, "revise", null, async vacancy =>
    {
        if (!vacancy.CanRevise)
        {
            return "invalid_transition";
        }

        if (request.Title == "" || request.Location == "" ||
            (request.Title is null && request.Location is null && request.EmploymentType is null && request.Content is null
                && request.HiringManagerMembershipId is null))
        {
            return "invalid_input";
        }

        var managerId = request.HiringManagerMembershipId ?? vacancy.HiringManagerMembershipId;
        if (managerId is not Guid manager || !await ManagerAppliesAsync(vacancy.OrganizationId, vacancy.DepartmentId, manager, cancellationToken))
        {
            return "invalid_hiring_manager";
        }

        vacancy.Revise(request.Title ?? vacancy.Title, request.Location ?? vacancy.Location, request.EmploymentType ?? vacancy.EmploymentType,
            request.Content?.ToContent() ?? new VacancyContent(vacancy.Description, vacancy.Requirements, vacancy.Responsibilities, vacancy.Criteria,
                vacancy.SalaryMinMinor, vacancy.SalaryMaxMinor, vacancy.Currency), manager, clock.GetUtcNow());
        return null;
    }, cancellationToken);

    public Task<Result<StaffVacancyDetail>> ActAsync(SessionActor actor, Guid id, VacancyAction action, int version, string? reason,
        CancellationToken cancellationToken) => ChangeAsync(actor, id,
        action is VacancyAction.Approve or VacancyAction.RejectApproval ? UserRole.HiringManager : UserRole.Hr,
        version, action.ToString(), reason, async vacancy =>
        {
            if ((action == VacancyAction.Submit && vacancy.Status == VacancyStatus.Draft
                || action == VacancyAction.Reopen && vacancy.Status == VacancyStatus.Closed)
                && (vacancy.HiringManagerMembershipId is not Guid managerId
                    || !await ManagerAppliesAsync(vacancy.OrganizationId, vacancy.DepartmentId, managerId, cancellationToken)))
            {
                return "invalid_hiring_manager";
            }

            var now = clock.GetUtcNow();
            try
            {
                switch (action)
                {
                    case VacancyAction.Submit: vacancy.Submit(now); break;
                    case VacancyAction.Approve: vacancy.Approve(now); break;
                    case VacancyAction.RejectApproval: vacancy.RejectApproval(reason!, now); break;
                    case VacancyAction.Publish: vacancy.Publish(now); break;
                    case VacancyAction.Pause: vacancy.Pause(now); break;
                    case VacancyAction.Reopen: vacancy.Reopen(now); break;
                    case VacancyAction.Close: vacancy.Close(now); break;
                    case VacancyAction.Archive: vacancy.Archive(now); break;
                    default: throw new ArgumentOutOfRangeException(nameof(action));
                }
            }
            catch (InvalidOperationException)
            {
                return "invalid_transition";
            }

            return null;
        }, cancellationToken);

    private async Task<Result<StaffVacancyDetail>> ChangeAsync(SessionActor actor, Guid id, UserRole requiredRole, int version,
        string action, string? reason, Func<Vacancy, Task<string?>> mutate, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var organization = await database.LockOrganizationAsync(actor.OrganizationId!.Value, cancellationToken);
        if (organization is null || !await MembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        var vacancy = await VisibleTo(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (vacancy is null)
        {
            return new Result<StaffVacancyDetail>.Failure("not_found");
        }

        if (actor.Role != requiredRole)
        {
            return new Result<StaffVacancyDetail>.Failure("forbidden");
        }

        if (version != vacancy.Version)
        {
            return new Result<StaffVacancyDetail>.Failure("version_conflict");
        }

        if (await mutate(vacancy) is string error)
        {
            return new Result<StaffVacancyDetail>.Failure(error);
        }

        var result = await SaveAsync(vacancy, organization.Name, actor, action, reason, cancellationToken);
        if (result is Result<StaffVacancyDetail>.Success)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    private async Task<Result<StaffVacancyDetail>> SaveAsync(Vacancy vacancy, string companyName, SessionActor actor,
        string action, string? reason, CancellationToken cancellationToken)
    {
        database.Add(new VacancyActivity(vacancy.Id, vacancy.Version, actor.MembershipId!.Value, action, vacancy.Status,
            vacancy.UpdatedAt, reason?.Trim()));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            return Success(vacancy, companyName);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new Result<StaffVacancyDetail>.Failure("version_conflict");
        }
    }

    private IQueryable<Vacancy> VisibleTo(SessionActor actor)
    {
        var vacancies = database.Set<Vacancy>().Where(row => row.OrganizationId == actor.OrganizationId);
        vacancies = actor.Role == UserRole.Hr ? vacancies.Where(row => row.RecruiterMembershipId == actor.MembershipId)
            : vacancies.Where(row => row.HiringManagerMembershipId == actor.MembershipId);
        if (actor.DepartmentId.HasValue)
        {
            var departments = database.DepartmentsInScope(actor.OrganizationId!.Value, actor.DepartmentId);
            vacancies = vacancies.Where(row => departments.Any(department => department.Id == row.DepartmentId));
        }

        return vacancies;
    }

    private Task<bool> MembershipStillActiveAsync(SessionActor actor, CancellationToken cancellationToken) => database.Memberships.AnyAsync(
        row => row.Id == actor.MembershipId && row.UserId == actor.UserId && row.OrganizationId == actor.OrganizationId
            && row.IsActive && row.Role == actor.Role && row.DepartmentId == actor.DepartmentId, cancellationToken);

    private async Task<bool> ManagerAppliesAsync(Guid organizationId, Guid? departmentId, Guid managerId, CancellationToken cancellationToken)
    {
        var manager = await database.Memberships.AsNoTracking().SingleOrDefaultAsync(row => row.Id == managerId
            && row.OrganizationId == organizationId && row.Role == UserRole.HiringManager && row.IsActive, cancellationToken);
        return manager is not null && (manager.DepartmentId is null || departmentId.HasValue
            && await database.DepartmentsInScope(organizationId, manager.DepartmentId).AnyAsync(row => row.Id == departmentId, cancellationToken));
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Hr or UserRole.HiringManager;

    private static Result<StaffVacancyDetail> Success(Vacancy row, string companyName) => new Result<StaffVacancyDetail>.Success(new(
        row.Id, row.Title, companyName, row.Location, row.EmploymentType, row.SalaryMinMinor, row.SalaryMaxMinor, row.Currency,
        row.Status, row.Version, row.UpdatedAt, row.DepartmentId, [row.RecruiterMembershipId!.Value, row.HiringManagerMembershipId!.Value],
        row.HiringManagerMembershipId, row.Description, row.Requirements, row.Responsibilities, row.Criteria, row.CreatedAt, row.ApprovedAt,
        row.PublishedAt, row.ClosedAt, row.ApprovalRejectionReason));
}
