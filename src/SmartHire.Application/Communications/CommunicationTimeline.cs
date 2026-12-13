using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Communications;

public enum CommunicationEventKind
{
    MessageSent,
    MessageReplied,
    CommentAdded,
    FollowUpScheduled,
    FollowUpRescheduled,
    FollowUpCompleted
}

public sealed record CommunicationEvent(CommunicationEventKind Kind, Guid ResourceId, DateTimeOffset OccurredAt, int? Version);

public interface ICommunicationTimeline
{
    Task<Result<PagedResult<CommunicationEvent>>> ReadAsync(SessionActor actor, Guid applicationId, PageRequest page,
        bool oldestFirst, CancellationToken cancellationToken);
}
