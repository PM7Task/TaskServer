using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Communications;

internal sealed class CommunicationTimeline(SmartHireDbContext database) : ICommunicationTimeline
{
    public async Task<Result<PagedResult<CommunicationEvent>>> ReadAsync(SessionActor actor, Guid applicationId, PageRequest page,
        bool oldestFirst, CancellationToken cancellationToken)
    {
        var candidate = actor is { Role: UserRole.Candidate, OrganizationId: null, MembershipId: null };
        if (!candidate && !actor.CanReadVacancies())
        {
            return new Result<PagedResult<CommunicationEvent>>.Failure("forbidden");
        }

        var applications = (candidate
            ? database.ApplicationsForCandidate(actor.UserId)
            : database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor))).Where(row => row.Id == applicationId);
        if (!await applications.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<CommunicationEvent>>.Failure("not_found");
        }

        var messages = from message in database.Set<StoredApplicationMessage>().AsNoTracking()
                       join application in applications on new { message.OrganizationId, Id = message.ApplicationId }
                           equals new { application.OrganizationId, application.Id }
                       select message;
        var rows = messages.Where(message => !candidate || message.CandidateUserId == actor.UserId)
            .Select(message => new TimelineRow
            {
                Kind = message.ReplyToId == null ? CommunicationEventKind.MessageSent : CommunicationEventKind.MessageReplied,
                ResourceId = message.Id,
                OccurredAt = message.CreatedAt,
                Version = null
            });
        if (!candidate)
        {
            var comments = from comment in database.Set<StoredApplicationComment>().AsNoTracking()
                           join application in applications on new { comment.OrganizationId, Id = comment.ApplicationId }
                               equals new { application.OrganizationId, application.Id }
                           select new TimelineRow
                           {
                               Kind = CommunicationEventKind.CommentAdded,
                               ResourceId = comment.Id,
                               OccurredAt = comment.CreatedAt,
                               Version = null
                           };
            rows = actor.Role == UserRole.HiringManager ? comments : rows.Concat(comments).Concat(FollowUps(messages));
        }

        var ordered = oldestFirst ? rows.OrderBy(row => row.OccurredAt) : rows.OrderByDescending(row => row.OccurredAt);
        var result = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Kind).ThenBy(row => row.ResourceId).ThenBy(row => row.Version)
            .Select(row => new CommunicationEvent(row.Kind, row.ResourceId, row.OccurredAt, row.Version)), page, cancellationToken);
        return new Result<PagedResult<CommunicationEvent>>.Success(result);
    }

    private IQueryable<TimelineRow> FollowUps(IQueryable<StoredApplicationMessage> messages) =>
        from item in database.Set<StoredMessageFollowUpEvent>().AsNoTracking()
        join message in messages on new { item.OrganizationId, Id = item.MessageId } equals new { message.OrganizationId, message.Id }
        select new TimelineRow
        {
            Kind = item.Completed ? CommunicationEventKind.FollowUpCompleted
                : item.Version == 1 ? CommunicationEventKind.FollowUpScheduled : CommunicationEventKind.FollowUpRescheduled,
            ResourceId = item.MessageId,
            OccurredAt = item.OccurredAt,
            Version = item.Version
        };

    private sealed class TimelineRow
    {
        public CommunicationEventKind Kind { get; init; }
        public Guid ResourceId { get; init; }
        public DateTimeOffset OccurredAt { get; init; }
        public int? Version { get; init; }
    }
}
