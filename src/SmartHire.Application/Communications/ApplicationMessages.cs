using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Communications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MessageTemplateReference(Guid Id, [Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SendApplicationMessageRequest(
    MessageTemplateReference? Template,
    [StringLength(250), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string? Subject,
    [StringLength(8000), RegularExpression(@"[^\x00]+")] string? Body,
    bool SendEmail = false);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReplyToMessageRequest([Required, StringLength(8000), RegularExpression(@"[^\x00]+")] string Body);

public enum ApplicationMessageDirection { ToCandidate, ToRecruiter }

public sealed record ApplicationMessage(Guid Id, Guid ApplicationId, Guid? ReplyToId, ApplicationMessageDirection Direction,
    string Subject, string Body, DateTimeOffset CreatedAt);

public enum MessageEmailStatus { Pending, Sent, Failed }

public sealed record MessageEmailDelivery(MessageEmailStatus Status, DateTimeOffset? SentAt);

public sealed record ApplicationMessageDelivery(Guid MessageId, string Channel, string Status, DateTimeOffset DeliveredAt)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MessageEmailDelivery? Email { get; init; }
}

public sealed record CommunicationQuery(PageRequest Page, string? Search, bool OldestFirst);

public interface IApplicationMessages
{
    Task<Result<PagedResult<ApplicationMessage>>> ListAsync(SessionActor actor, Guid applicationId, CommunicationQuery query,
        CancellationToken cancellationToken);
    Task<Result<PagedResult<ApplicationMessage>>> MineAsync(SessionActor actor, CommunicationQuery query, CancellationToken cancellationToken);
    Task<Result<ApplicationMessage>> SendAsync(SessionActor actor, Guid applicationId, SendApplicationMessageRequest request,
        CancellationToken cancellationToken);
    Task<Result<ApplicationMessage>> ReplyAsync(SessionActor actor, Guid messageId, ReplyToMessageRequest request,
        CancellationToken cancellationToken);
    Task<Result<ApplicationMessageDelivery>> GetDeliveryAsync(SessionActor actor, Guid messageId, CancellationToken cancellationToken);
    Task<Result<MessageFollowUp>> SaveFollowUpAsync(SessionActor actor, Guid messageId, SaveMessageFollowUpRequest request,
        CancellationToken cancellationToken);
    Task<Result<MessageFollowUp>> GetFollowUpAsync(SessionActor actor, Guid messageId, CancellationToken cancellationToken);
}
