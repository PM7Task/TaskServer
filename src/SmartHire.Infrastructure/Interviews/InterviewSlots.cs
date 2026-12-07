using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewSlots(SmartHireDbContext database, InterviewScheduling scheduling, TimeProvider clock, AuthPersistence audit) : IInterviewSlots
{
    public async Task<Result<PagedResult<InterviewSlotDetail>>> ListAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken)
    {
        if (!InterviewScheduling.IsCandidate(actor) && !InterviewScheduling.IsStaff(actor))
        {
            return Fail<PagedResult<InterviewSlotDetail>>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (interview is null)
        {
            return Fail<PagedResult<InterviewSlotDetail>>("not_found");
        }

        var canBook = interview.StartAt is null && interview.Status == InterviewStatus.Scheduled
            && await InterviewApplications(interview.OrganizationId).AnyAsync(row => row.Id == interview.ApplicationId, cancellationToken);
        var now = clock.SubmissionTime();
        var busy = OtherReservations(interview);
        var rows = SlotsFor(interview).AsNoTracking().OrderBy(slot => slot.StartAt).ThenBy(slot => slot.Id)
            .Select(slot => new InterviewSlotDetail(slot.Id, slot.StartAt, slot.EndAt,
                canBook && slot.StartAt > now && !busy.Any(row => row.StartAt < slot.EndAt && row.EndAt > slot.StartAt), slot.Version));
        return new Result<PagedResult<InterviewSlotDetail>>.Success(await DatabasePaging.ReadAsync(rows, page, cancellationToken));
    }

    public async Task<Result<InterviewSlotDetail>> PublishAsync(SessionActor actor, Guid id, PublishInterviewSlotRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Fail<InterviewSlotDetail>("forbidden");
        }

        var start = InterviewScheduling.NormalizeTime(request.StartAt);
        var end = InterviewScheduling.NormalizeTime(request.EndAt);
        if (end <= start || start <= clock.SubmissionTime())
        {
            return Fail<InterviewSlotDetail>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Fail<InterviewSlotDetail>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (interview is null)
        {
            return Fail<InterviewSlotDetail>("not_found");
        }

        if (interview.StartAt.HasValue || interview.Status != InterviewStatus.Scheduled
            || !await InterviewApplications(organization).AnyAsync(row => row.Id == interview.ApplicationId, cancellationToken))
        {
            return Fail<InterviewSlotDetail>("invalid_transition");
        }

        if (await SlotsFor(interview).AnyAsync(slot => slot.StartAt == start && slot.EndAt == end, cancellationToken))
        {
            return Fail<InterviewSlotDetail>("slot_exists");
        }

        if (start <= clock.SubmissionTime())
        {
            return Fail<InterviewSlotDetail>("invalid_input");
        }

        var slot = new StoredInterviewSlot(organization, id, Guid.NewGuid(), start, end);
        var available = !await OtherReservations(interview).AnyAsync(row => row.StartAt < end && row.EndAt > start, cancellationToken);
        database.Add(slot);
        await audit.RecordAsync("interview_slot_published", true, cancellationToken, actor.UserId, actor.SessionId, organization);
        await transaction.CommitAsync(cancellationToken);
        return new Result<InterviewSlotDetail>.Success(new(slot.Id, start, end, available, slot.Version));
    }

    public async Task<Result<InterviewBookingReceipt>> BookAsync(SessionActor actor, Guid id, BookInterviewRequest request, Guid key,
        CancellationToken cancellationToken)
    {
        if (!InterviewScheduling.IsCandidate(actor))
        {
            return Fail<InterviewBookingReceipt>("forbidden");
        }

        if (request.SlotId == Guid.Empty || key == Guid.Empty)
        {
            return Fail<InterviewBookingReceipt>("invalid_input");
        }

        var visible = scheduling.Visible(actor).Where(row => row.Id == id);
        var organizationId = await visible.Select(row => (Guid?)row.OrganizationId).SingleOrDefaultAsync(cancellationToken);
        if (organizationId is not Guid organization)
        {
            return Fail<InterviewBookingReceipt>("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null)
        {
            return Fail<InterviewBookingReceipt>("not_found");
        }

        var interview = await visible.AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (interview is null)
        {
            return Fail<InterviewBookingReceipt>("not_found");
        }

        var now = clock.SubmissionTime();
        var receipts = database.Set<StoredInterviewBookingRequest>().Where(row => row.OrganizationId == organization);
        await receipts.Where(row => row.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        var previous = await receipts.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == actor.UserId && row.Key == key, cancellationToken);
        if (previous is not null)
        {
            return previous.InterviewId == id && previous.SlotId == request.SlotId
                ? BookingResult(previous) : Fail<InterviewBookingReceipt>("idempotency_conflict");
        }

        var slot = await SlotsFor(interview).SingleOrDefaultAsync(row => row.Id == request.SlotId, cancellationToken);
        if (slot is null)
        {
            return Fail<InterviewBookingReceipt>("not_found");
        }

        if (interview.StartAt.HasValue || slot.StartAt <= now)
        {
            return Fail<InterviewBookingReceipt>("slot_taken");
        }

        var department = await (from application in InterviewApplications(organization)
                                join vacancy in database.Set<Vacancy>().AsNoTracking() on new { application.OrganizationId, application.VacancyId }
                                    equals new { vacancy.OrganizationId, VacancyId = vacancy.Id }
                                where application.Id == interview.ApplicationId
                                select new { vacancy.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
        if (interview.Status != InterviewStatus.Scheduled || department is null)
        {
            return Fail<InterviewBookingReceipt>("invalid_transition");
        }

        var seats = await database.Set<InterviewReservation>().Where(row => row.OrganizationId == organization && row.InterviewId == id)
            .ToArrayAsync(cancellationToken);
        foreach (var seat in seats.Where(row => row.MembershipId.HasValue))
        {
            if (!await database.AssignmentAppliesAsync(organization, department.DepartmentId, seat.MembershipId!.Value, UserRole.Interviewer,
                cancellationToken))
            {
                return Fail<InterviewBookingReceipt>("slot_taken");
            }
        }

        if (slot.StartAt <= clock.SubmissionTime())
        {
            return Fail<InterviewBookingReceipt>("slot_taken");
        }

        interview.Book(slot.StartAt, slot.EndAt);
        foreach (var seat in seats)
        {
            seat.StartAt = slot.StartAt;
            seat.EndAt = slot.EndAt;
        }

        slot.Version = checked(slot.Version + 1);
        var receipt = new StoredInterviewBookingRequest(organization, actor.UserId, key, id, slot.Id, slot.StartAt, slot.EndAt, interview.Version,
            now.AddHours(24));
        database.Add(receipt);
        database.Add(new StoredSlotBooking(organization, id, slot.Id, Guid.NewGuid()));
        try
        {
            await audit.RecordAsync("interview_booked", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Fail<InterviewBookingReceipt>("version_conflict");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.ExclusionViolation, ConstraintName: InterviewConfiguration.ScheduleConstraint })
        {
            return Fail<InterviewBookingReceipt>("slot_taken");
        }

        return BookingResult(receipt);
    }

    private IQueryable<StoredInterviewSlot> SlotsFor(Interview interview) => database.Set<StoredInterviewSlot>()
        .Where(slot => slot.OrganizationId == interview.OrganizationId && slot.InterviewId == interview.Id);

    private IQueryable<InterviewReservation> OtherReservations(Interview interview)
    {
        var reservations = database.Set<InterviewReservation>().AsNoTracking().Where(row => row.OrganizationId == interview.OrganizationId);
        var subjects = reservations.Where(row => row.InterviewId == interview.Id).Select(row => row.SubjectId);
        return reservations.Where(row => row.InterviewId != interview.Id && row.ReleasedAt == null && subjects.Contains(row.SubjectId));
    }

    private IQueryable<CandidateApplication> InterviewApplications(Guid organization) =>
        InterviewScheduling.BookableApplications(database).Where(row => row.OrganizationId == organization);

    private static Result<InterviewBookingReceipt> BookingResult(StoredInterviewBookingRequest row) =>
        new Result<InterviewBookingReceipt>.Success(new(row.InterviewId, row.SlotId, row.StartAt, row.EndAt, row.InterviewVersion));

    private static Result<T> Fail<T>(string code) => new Result<T>.Failure(code);
}
