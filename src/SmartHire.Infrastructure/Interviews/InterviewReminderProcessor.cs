using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewReminderProcessor(SmartHireDbContext database, TimeProvider clock)
{
    internal async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.SubmissionTime();
        // Claim the interview row shared with scheduling updates. A newer schedule becomes eligible independently.
        var claimed = await database.Set<Interview>().FromSql($"""
            SELECT i.* FROM interviews i
            JOIN applications a ON a.organization_id = i.organization_id AND a.id = i.application_id
            WHERE i.reminder_sent_for_schedule IS DISTINCT FROM i.schedule_version
                AND i.status IN ('Scheduled', 'Confirmed') AND i.start_at IS NOT NULL
                AND i.start_at > {now} AND i.start_at <= {now.AddHours(24)}
                AND a.canonical_stage = 'Interview' AND a.status_reason IS DISTINCT FROM {CandidateApplication.TransferredReason}
            ORDER BY i.start_at, i.id
            LIMIT 1 FOR UPDATE OF i SKIP LOCKED
            """).ToArrayAsync(cancellationToken);
        var interview = claimed.SingleOrDefault();
        if (interview is null)
        {
            return false;
        }

        var destination = await (from application in InterviewScheduling.BookableApplications(database)
                                 join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                                     on new { application.OrganizationId, Id = application.CandidateId }
                                     equals new { candidate.OrganizationId, candidate.Id }
                                 join vacancy in database.Set<Vacancy>().AsNoTracking()
                                     on new { application.OrganizationId, Id = application.VacancyId }
                                     equals new { vacancy.OrganizationId, vacancy.Id }
                                 where application.Id == interview.ApplicationId && application.OrganizationId == interview.OrganizationId
                                 select new { application.CandidateId, candidate.UserId, vacancy.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
        if (destination is null || interview.StartAt <= clock.SubmissionTime())
        {
            return true;
        }

        var reservations = await database.Set<InterviewReservation>().AsNoTracking()
            .Where(row => row.OrganizationId == interview.OrganizationId && row.InterviewId == interview.Id && row.ReleasedAt == null)
            .ToArrayAsync(cancellationToken);
        if (destination.UserId is Guid userId && reservations.Any(row => row.MembershipId is null && row.SubjectId == destination.CandidateId))
        {
            Add(interview, userId, null, now);
        }

        foreach (var seat in reservations)
        {
            if (seat.MembershipId is Guid membershipId && await database.AssignmentAppliesAsync(interview.OrganizationId,
                destination.DepartmentId, membershipId, UserRole.Interviewer, cancellationToken))
            {
                Add(interview, seat.SubjectId, membershipId, now);
            }
        }

        if (interview.StartAt > clock.SubmissionTime())
        {
            database.Entry(interview).Property<int?>("ReminderSentForSchedule").CurrentValue = interview.ScheduleVersion;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    private void Add(Interview interview, Guid userId, Guid? membershipId, DateTimeOffset now) =>
        database.Add(new StoredApplicationNotification(Guid.NewGuid(), interview.OrganizationId, interview.ApplicationId, userId, membershipId,
            ApplicationNotificationType.InterviewReminder, ApplicationStage.Interview, now)
        {
            InterviewId = interview.Id,
            InterviewScheduleVersion = interview.ScheduleVersion
        });
}
