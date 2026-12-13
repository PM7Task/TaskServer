using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Notifications;

public enum NotificationKind { NewApplication, ApplicationStatusChanged, InterviewReminder, OfferResponded, ApplicationCommentMentioned }

public sealed record Notification(Guid Id, NotificationKind Type, string Title, string Body, string EntityType, Guid? EntityId,
    DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

public interface INotificationInbox
{
    Task<PagedResult<Notification>> ListAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken);
}
