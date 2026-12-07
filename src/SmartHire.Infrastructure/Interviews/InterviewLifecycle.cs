using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewLifecycle(SmartHireDbContext database, InterviewScheduling scheduling, TimeProvider clock, AuthPersistence audit)
    : IInterviewLifecycle
{
    public Task<Result<InterviewLifecycleReceipt>> CompleteAsync(SessionActor actor, Guid id, CompleteInterviewRequest request,
        CancellationToken cancellationToken) => ApplyAsync(actor, id, request.Version, InterviewAction.Complete, null, null, cancellationToken);

    public Task<Result<InterviewLifecycleReceipt>> NoShowAsync(SessionActor actor, Guid id, InterviewNoShowRequest request,
        CancellationToken cancellationToken) => ApplyAsync(actor, id, request.Version, InterviewAction.NoShow, request.Reason, null, cancellationToken);

    public Task<Result<InterviewLifecycleReceipt>> ConfirmAsync(SessionActor actor, Guid id, ConfirmInterviewRequest request,
        CancellationToken cancellationToken) => ApplyAsync(actor, id, request.Version, InterviewAction.Confirm, null, null, cancellationToken);

    public Task<Result<InterviewLifecycleReceipt>> CancelAsync(SessionActor actor, Guid id, CancelInterviewRequest request,
        CancellationToken cancellationToken) => ApplyAsync(actor, id, request.Version, InterviewAction.Cancel, request.Reason, null, cancellationToken);

    public Task<Result<InterviewLifecycleReceipt>> RescheduleAsync(SessionActor actor, Guid id, RescheduleInterviewRequest request,
        CancellationToken cancellationToken) => ApplyAsync(actor, id, request.Version, InterviewAction.Reschedule, request.Reason,
        (InterviewScheduling.NormalizeTime(request.StartAt), InterviewScheduling.NormalizeTime(request.EndAt)), cancellationToken);

    private async Task<Result<InterviewLifecycleReceipt>> ApplyAsync(SessionActor actor, Guid id, int version, InterviewAction action,
        string? reason, (DateTimeOffset Start, DateTimeOffset End)? interval, CancellationToken cancellationToken)
    {
        var candidate = InterviewScheduling.IsCandidate(actor);
        var recruiter = actor.Role == UserRole.Hr && actor.CanReadVacancies();
        var allowed = action switch
        {
            InterviewAction.Confirm => candidate,
            InterviewAction.Cancel => candidate || recruiter,
            _ => recruiter
        };
        if (!allowed)
        {
            return Failure("forbidden");
        }

        if (action is InterviewAction.Cancel or InterviewAction.Reschedule or InterviewAction.NoShow && string.IsNullOrWhiteSpace(reason))
        {
            return Failure("invalid_input");
        }

        var visible = scheduling.Visible(actor).Where(row => row.Id == id);
        var organizationId = await visible.Select(row => (Guid?)row.OrganizationId).SingleOrDefaultAsync(cancellationToken);
        if (organizationId is not Guid organization)
        {
            return Failure("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || recruiter && !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        var interview = await visible.AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (interview is null)
        {
            return Failure("not_found");
        }

        if (interview.Version != version)
        {
            return Failure("version_conflict");
        }

        var previousStart = interview.StartAt;
        var previousEnd = interview.EndAt;
        var now = clock.SubmissionTime();
        var error = action switch
        {
            InterviewAction.Confirm => await ConfirmAsync(interview, now, cancellationToken),
            InterviewAction.Cancel => await CancelAsync(interview, now, candidate, cancellationToken),
            InterviewAction.Reschedule => await RescheduleAsync(interview, interval!.Value, cancellationToken),
            InterviewAction.Complete => RecordOutcome(interview, InterviewStatus.Completed, now),
            InterviewAction.NoShow => RecordOutcome(interview, InterviewStatus.NoShow, now),
            _ => throw new InvalidOperationException("Unexpected interview action.")
        };
        if (error is not null)
        {
            return Failure(error);
        }

        database.Add(new StoredInterviewActivity(organization, id, interview.Version, actor.UserId, action, reason?.Trim(),
            previousStart, previousEnd, now));
        var code = action switch
        {
            InterviewAction.Confirm => "interview_confirmed",
            InterviewAction.Cancel => "interview_cancelled",
            InterviewAction.Reschedule => "interview_rescheduled",
            InterviewAction.Complete => "interview_completed",
            InterviewAction.NoShow => "interview_no_show",
            _ => throw new InvalidOperationException("Unexpected interview action.")
        };
        try
        {
            await audit.RecordAsync(code, true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.ExclusionViolation, ConstraintName: InterviewConfiguration.ScheduleConstraint })
        {
            return Failure("schedule_conflict");
        }

        return new Result<InterviewLifecycleReceipt>.Success(new(id, interview.Status, interview.Version, interview.StartAt, interview.EndAt));
    }

    private async Task<string?> ConfirmAsync(Interview interview, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!interview.CanConfirm(now) || !await InterviewScheduling.BookableApplications(database)
            .AnyAsync(row => row.OrganizationId == interview.OrganizationId && row.Id == interview.ApplicationId, cancellationToken))
        {
            return "invalid_transition";
        }

        interview.Confirm(now);
        return null;
    }

    private async Task<string?> CancelAsync(Interview interview, DateTimeOffset now, bool candidate, CancellationToken cancellationToken)
    {
        if (!interview.CanCancel(now) || candidate && interview.StartAt is null)
        {
            return "invalid_transition";
        }

        interview.Cancel(now);
        await Seats(interview).ExecuteUpdateAsync(update => update.SetProperty(row => row.ReleasedAt, now), cancellationToken);
        await ReleaseSlotAsync(interview, now, cancellationToken);
        return null;
    }

    private async Task<string?> RescheduleAsync(Interview interview, (DateTimeOffset Start, DateTimeOffset End) interval,
        CancellationToken cancellationToken)
    {
        var department = await (from application in InterviewScheduling.BookableApplications(database)
                                join vacancy in database.Set<Vacancy>().AsNoTracking() on new { application.OrganizationId, application.VacancyId }
                                    equals new { vacancy.OrganizationId, VacancyId = vacancy.Id }
                                where application.Id == interview.ApplicationId && application.OrganizationId == interview.OrganizationId
                                select new { vacancy.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
        if (department is null || !interview.CanReschedule(clock.SubmissionTime()))
        {
            return "invalid_transition";
        }

        var seats = await Seats(interview).ToArrayAsync(cancellationToken);
        foreach (var seat in seats.Where(row => row.MembershipId.HasValue))
        {
            if (!await database.AssignmentAppliesAsync(interview.OrganizationId, department.DepartmentId, seat.MembershipId!.Value,
                UserRole.Interviewer, cancellationToken))
            {
                return "invalid_participant";
            }
        }

        var now = clock.SubmissionTime();
        if (!interview.CanReschedule(now))
        {
            return "invalid_transition";
        }

        if (interval.Start <= now || interval.End <= interval.Start || (interval.Start == interview.StartAt && interval.End == interview.EndAt))
        {
            return "invalid_input";
        }

        interview.Reschedule(interval.Start, interval.End, now);
        foreach (var seat in seats)
        {
            seat.StartAt = interval.Start;
            seat.EndAt = interval.End;
        }

        await ReleaseSlotAsync(interview, now, cancellationToken);
        return null;
    }

    private IQueryable<InterviewReservation> Seats(Interview interview) => database.Set<InterviewReservation>()
        .Where(row => row.OrganizationId == interview.OrganizationId && row.InterviewId == interview.Id && row.ReleasedAt == null);

    private Task<int> ReleaseSlotAsync(Interview interview, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.Set<StoredSlotBooking>().Where(row => row.OrganizationId == interview.OrganizationId && row.InterviewId == interview.Id
            && row.CancelledAt == null).ExecuteUpdateAsync(update => update.SetProperty(row => row.CancelledAt, now), cancellationToken);

    private static string? RecordOutcome(Interview interview, InterviewStatus status, DateTimeOffset now)
    {
        if (!interview.CanRecordOutcome(now))
        {
            return "invalid_transition";
        }

        interview.RecordOutcome(status, now);
        return null;
    }

    private static Result<InterviewLifecycleReceipt> Failure(string code) => new Result<InterviewLifecycleReceipt>.Failure(code);
}
