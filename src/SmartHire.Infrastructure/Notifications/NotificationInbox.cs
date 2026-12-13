using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Notifications;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Interviews;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Notifications;

internal sealed class NotificationInbox(SmartHireDbContext database, InterviewScheduling interviews) : INotificationInbox
{
    public async Task<PagedResult<Notification>> ListAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken)
    {
        var rows = database.Set<StoredApplicationNotification>().AsNoTracking().Where(row => row.UserId == actor.UserId);
        IQueryable<StoredApplicationNotification> applications;
        if (InterviewScheduling.IsCandidate(actor))
        {
            rows = rows.Where(row => row.MembershipId == null);
            var owned = from application in database.Set<CandidateApplication>()
                        join candidate in database.Set<RecruitingCandidate>().Where(row => row.UserId == actor.UserId)
                            on new { application.OrganizationId, Id = application.CandidateId } equals new { candidate.OrganizationId, candidate.Id }
                        select application;
            applications = rows.Where(row => row.Type == ApplicationNotificationType.ApplicationStatusChanged
                && owned.Any(application => application.Id == row.ApplicationId && application.OrganizationId == row.OrganizationId));
        }
        else
        {
            rows = rows.Where(row => row.MembershipId == actor.MembershipId && row.OrganizationId == actor.OrganizationId
                && database.Memberships.Any(member => member.Id == actor.MembershipId && member.OrganizationId == actor.OrganizationId
                    && member.UserId == actor.UserId && member.IsActive && member.Role == actor.Role && member.DepartmentId == actor.DepartmentId));
            var assigned = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));
            applications = actor.CanReadVacancies()
                ? rows.Where(row => (row.Type == ApplicationNotificationType.ApplicationCommentMentioned
                    || (actor.Role == UserRole.Hr
                        && (row.Type == ApplicationNotificationType.NewApplication || row.Type == ApplicationNotificationType.OfferResponded)))
                    && assigned.Any(application => application.Id == row.ApplicationId && application.OrganizationId == row.OrganizationId))
                : rows.Where(row => false);
        }

        if (InterviewScheduling.IsCandidate(actor) || actor.Role == UserRole.Interviewer)
        {
            var visible = interviews.Visible(actor);
            var pending = InterviewScheduling.BookableApplications(database);
            var reminders = rows.Where(row => row.Type == ApplicationNotificationType.InterviewReminder
                && visible.Any(interview => interview.OrganizationId == row.OrganizationId && interview.Id == row.InterviewId
                    && interview.ScheduleVersion == row.InterviewScheduleVersion && interview.Status != InterviewStatus.Cancelled)
                && pending.Any(application => application.Id == row.ApplicationId && application.OrganizationId == row.OrganizationId));
            applications = applications.Concat(reminders);
        }

        var result = await DatabasePaging.ReadAsync(applications.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id),
            page, cancellationToken);
        return new PagedResult<Notification>(result.Items.Select(ToNotification).ToArray(), result.Page, result.PageSize, result.Total);
    }

    private static Notification ToNotification(StoredApplicationNotification row) => row.Type switch
    {
        ApplicationNotificationType.InterviewReminder => new(row.Id, NotificationKind.InterviewReminder, "Upcoming interview",
            "Open the interview to see the scheduled time and details.", "interview", row.InterviewId, row.CreatedAt, row.ReadAt),
        ApplicationNotificationType.NewApplication => new(row.Id, NotificationKind.NewApplication, "New application",
            "An application is ready for review.", "application", row.ApplicationId, row.CreatedAt, row.ReadAt),
        ApplicationNotificationType.ApplicationStatusChanged => new(row.Id, NotificationKind.ApplicationStatusChanged, "Application status changed",
            "Open the application to see its current status.", "application", row.ApplicationId, row.CreatedAt, row.ReadAt),
        ApplicationNotificationType.OfferResponded => new(row.Id, NotificationKind.OfferResponded, "Offer response received",
            "Open the application to see the candidate's response.", "application", row.ApplicationId, row.CreatedAt, row.ReadAt),
        ApplicationNotificationType.ApplicationCommentMentioned => new(row.Id, NotificationKind.ApplicationCommentMentioned,
            "Mentioned in an application comment", "Open the application to read the internal comment.", "application",
            row.ApplicationId, row.CreatedAt, row.ReadAt),
        _ => throw new InvalidOperationException("Unknown notification type.")
    };
}
