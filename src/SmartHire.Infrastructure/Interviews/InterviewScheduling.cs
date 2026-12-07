using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewScheduling(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IInterviews
{
    public async Task<Result<StaffInterviewDetail>> ScheduleAsync(SessionActor actor, ScheduleInterviewRequest request, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Fail<StaffInterviewDetail>("forbidden");
        }

        var start = request.StartAt is DateTimeOffset requestedStart ? NormalizeTime(requestedStart) : (DateTimeOffset?)null;
        var end = request.EndAt is DateTimeOffset requestedEnd ? NormalizeTime(requestedEnd) : (DateTimeOffset?)null;
        var location = request.LocationOrJoinUrl.Trim();
        var panel = request.InterviewerMembershipIds;
        if (request.ApplicationId == Guid.Empty || request.Mode is not InterviewMode mode
            || !Interview.IsValidSchedule(start, end, clock.SubmissionTime(), mode, location) || panel.Contains(Guid.Empty)
            || panel.Distinct().Count() != panel.Length)
        {
            return Fail<StaffInterviewDetail>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Fail<StaffInterviewDetail>("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor).AsNoTracking();
        var target = await (from application in database.Set<CandidateApplication>().AsNoTracking()
                            join vacancy in vacancies on new { application.OrganizationId, application.VacancyId }
                                equals new { vacancy.OrganizationId, VacancyId = vacancy.Id }
                            where application.Id == request.ApplicationId
                            select new { Application = application, vacancy.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return Fail<StaffInterviewDetail>("not_found");
        }

        if (target.Application.CanonicalStage != ApplicationStage.Interview || !target.Application.CanWithdraw)
        {
            return Fail<StaffInterviewDetail>("invalid_transition");
        }

        var members = await database.Memberships.AsNoTracking().Where(row => row.OrganizationId == organization && panel.Contains(row.Id)
            && row.IsActive && row.Role == UserRole.Interviewer).ToArrayAsync(cancellationToken);
        if (members.Length != panel.Length || members.Select(member => member.UserId).Append(target.Application.CandidateId).Distinct().Count() != panel.Length + 1)
        {
            return Fail<StaffInterviewDetail>("invalid_participant");
        }

        foreach (var member in members.Where(member => member.DepartmentId.HasValue))
        {
            if (!target.DepartmentId.HasValue || !await database.DepartmentsInScope(organization, member.DepartmentId)
                .AnyAsync(department => department.Id == target.DepartmentId, cancellationToken))
            {
                return Fail<StaffInterviewDetail>("invalid_participant");
            }
        }

        var now = clock.SubmissionTime();
        if (start < now)
        {
            return Fail<StaffInterviewDetail>("invalid_input");
        }

        var interview = new Interview(Guid.NewGuid(), organization, target.Application.Id, start, end, mode, location, now);
        database.Add(interview);
        database.Add(new InterviewReservation(organization, interview.Id, target.Application.CandidateId, null) { StartAt = start, EndAt = end });
        database.AddRange(members.Select(member => new InterviewReservation(organization, interview.Id, member.UserId, member.Id)
        { StartAt = start, EndAt = end }));
        try
        {
            await audit.RecordAsync("interview_scheduled", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.ExclusionViolation, ConstraintName: InterviewConfiguration.ScheduleConstraint })
        {
            return Fail<StaffInterviewDetail>("schedule_conflict");
        }

        return new Result<StaffInterviewDetail>.Success(ToStaffDetail(interview, panel.Order().ToArray(), Actions(interview, actor.Role, now, true)));
    }

    public async Task<Result<PagedResult<InterviewDetail>>> ListAsync(SessionActor actor, InterviewQuery query, bool candidateView,
        CancellationToken cancellationToken)
    {
        if (candidateView ? !IsCandidate(actor) : !IsStaff(actor))
        {
            return Fail<PagedResult<InterviewDetail>>("forbidden");
        }

        if (query.From >= query.To)
        {
            return Fail<PagedResult<InterviewDetail>>("invalid_range");
        }

        var rows = Visible(actor);
        if (query.From is DateTimeOffset from)
        {
            rows = rows.Where(row => row.StartAt >= from.ToUniversalTime());
        }

        if (query.To is DateTimeOffset to)
        {
            rows = rows.Where(row => row.StartAt < to.ToUniversalTime());
        }

        var page = await DatabasePaging.ReadAsync(rows.OrderBy(row => row.StartAt).ThenBy(row => row.Id), query.Page, cancellationToken);
        var pending = candidateView || actor.Role == UserRole.Hr
            ? page.Items.Where(row => row.IsActive).Select(row => row.ApplicationId).Distinct().ToArray() : [];
        var bookable = pending.Length > 0
            ? await BookableApplications(database).Where(row => pending.Contains(row.Id)).Select(row => row.Id).ToArrayAsync(cancellationToken)
            : [];
        var now = clock.SubmissionTime();
        return new Result<PagedResult<InterviewDetail>>.Success(new(page.Items.Select(row => ToDetail(row,
            Actions(row, actor.Role, now, bookable.Contains(row.ApplicationId)))).ToArray(),
            page.Page, page.PageSize, page.Total));
    }

    public async Task<Result<InterviewDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor) && !IsStaff(actor))
        {
            return Fail<InterviewDetail>("forbidden");
        }

        var row = await Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return Fail<InterviewDetail>("not_found");
        }

        var canBook = IsCandidate(actor) && row.IsActive
            && await BookableApplications(database).AnyAsync(application => application.Id == row.ApplicationId, cancellationToken);
        return new Result<InterviewDetail>.Success(ToDetail(row, Actions(row, actor.Role, clock.SubmissionTime(), canBook)));
    }

    public async Task<Result<StaffInterviewDetail>> GetStaffDetailAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Fail<StaffInterviewDetail>("forbidden");
        }

        var row = await Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return Fail<StaffInterviewDetail>("not_found");
        }

        var panel = await database.Set<InterviewReservation>().AsNoTracking()
            .Where(seat => seat.OrganizationId == row.OrganizationId && seat.InterviewId == row.Id && seat.MembershipId.HasValue)
            .Select(seat => seat.MembershipId!.Value).Order().ToArrayAsync(cancellationToken);
        var canReschedule = actor.Role == UserRole.Hr && row.IsActive
            && await BookableApplications(database).AnyAsync(application => application.Id == row.ApplicationId, cancellationToken);
        var reason = row.Status == InterviewStatus.NoShow
            ? await database.Set<StoredInterviewActivity>().AsNoTracking().Where(entry => entry.OrganizationId == row.OrganizationId
                && entry.InterviewId == id && entry.Version == row.Version && entry.Action == InterviewAction.NoShow)
                .Select(entry => entry.Reason).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new Result<StaffInterviewDetail>.Success(ToStaffDetail(row, panel, Actions(row, actor.Role, clock.SubmissionTime(), canReschedule),
            reason));
    }

    internal IQueryable<Interview> Visible(SessionActor actor)
    {
        var rows = database.Set<Interview>().AsNoTracking();
        var seats = database.Set<InterviewReservation>().AsNoTracking();
        if (IsCandidate(actor))
        {
            var candidates = database.Set<RecruitingCandidate>().AsNoTracking().Where(row => row.UserId == actor.UserId);
            var own = database.Set<CandidateApplication>().AsNoTracking().Where(application => candidates.Any(candidate =>
                candidate.Id == application.CandidateId && candidate.OrganizationId == application.OrganizationId));
            return rows.Where(row => own.Any(application => application.Id == row.ApplicationId && application.OrganizationId == row.OrganizationId
                && seats.Any(seat => seat.OrganizationId == row.OrganizationId && seat.InterviewId == row.Id && seat.MembershipId == null
                    && seat.SubjectId == application.CandidateId)));
        }

        if (actor.Role == UserRole.Interviewer)
        {
            var organization = actor.OrganizationId!.Value;
            var vacancies = database.Set<Vacancy>().Where(row => row.OrganizationId == organization);
            if (actor.DepartmentId.HasValue)
            {
                var departments = database.DepartmentsInScope(organization, actor.DepartmentId);
                vacancies = vacancies.Where(row => departments.Any(department => department.Id == row.DepartmentId));
            }

            var assignedApplications = database.ApplicationsForVacancies(vacancies);
            return rows.Where(row => row.OrganizationId == organization
                && assignedApplications.Any(application => application.Id == row.ApplicationId)
                && seats.Any(seat => seat.OrganizationId == organization && seat.InterviewId == row.Id && seat.MembershipId == actor.MembershipId));
        }

        var authorized = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));
        return rows.Where(row => row.OrganizationId == actor.OrganizationId && authorized.Any(application => application.Id == row.ApplicationId));
    }

    internal static bool IsCandidate(SessionActor actor) => actor.Role == UserRole.Candidate && actor.OrganizationId is null && actor.MembershipId is null;

    internal static bool IsStaff(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Hr or UserRole.HiringManager or UserRole.Interviewer;

    internal static DateTimeOffset NormalizeTime(DateTimeOffset value) => new(
        value.UtcTicks - value.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);

    internal static IQueryable<CandidateApplication> BookableApplications(SmartHireDbContext database) => database.Set<CandidateApplication>()
        .AsNoTracking().ActiveApplications().Where(row => row.CanonicalStage == ApplicationStage.Interview);

    private static string[] Actions(Interview row, UserRole role, DateTimeOffset now, bool applicationAtInterview)
    {
        var actions = new List<string>(2);
        if (role == UserRole.Candidate)
        {
            if (row.Status == InterviewStatus.Scheduled && applicationAtInterview)
            {
                if (row.StartAt is null)
                {
                    actions.Add("book");
                }
                else if (row.CanConfirm(now))
                {
                    actions.Add("confirm");
                }
            }

            if (row.StartAt.HasValue && row.CanCancel(now))
            {
                actions.Add("cancel");
            }
        }
        else if (role == UserRole.Hr)
        {
            if (row.CanEditPlan(now))
            {
                actions.Add("editPlan");
            }

            if (row.CanCancel(now))
            {
                actions.Add("cancel");
                if (applicationAtInterview && row.CanReschedule(now))
                {
                    actions.Add("reschedule");
                }
            }
            else if (row.CanRecordOutcome(now))
            {
                actions.Add("complete");
                actions.Add("noShow");
            }
        }

        return actions.ToArray();
    }

    private static InterviewDetail ToDetail(Interview row, string[] actions) => new(row.Id, row.ApplicationId, row.StartAt, row.EndAt, row.Status,
        row.Mode, row.LocationOrJoinUrl, row.Version, actions);

    private static StaffInterviewDetail ToStaffDetail(Interview row, Guid[] panel, string[] actions, string? noShowReason = null) =>
        new(row.Id, row.ApplicationId, row.StartAt, row.EndAt, row.Status, row.Mode, row.LocationOrJoinUrl, row.Version, actions, panel,
            noShowReason);

    private static Result<T> Fail<T>(string code) => new Result<T>.Failure(code);
}
