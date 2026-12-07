using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Interviews;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublishInterviewSlotRequest(DateTimeOffset StartAt, DateTimeOffset EndAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BookInterviewRequest(Guid SlotId);

public sealed record InterviewSlotDetail(Guid Id, DateTimeOffset StartAt, DateTimeOffset EndAt, bool Available, int Version);

public sealed record InterviewBookingReceipt(Guid InterviewId, Guid SlotId, DateTimeOffset StartAt, DateTimeOffset EndAt, int Version);

public interface IInterviewSlots
{
    Task<Result<PagedResult<InterviewSlotDetail>>> ListAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken);
    Task<Result<InterviewSlotDetail>> PublishAsync(SessionActor actor, Guid id, PublishInterviewSlotRequest request, CancellationToken cancellationToken);
    Task<Result<InterviewBookingReceipt>> BookAsync(SessionActor actor, Guid id, BookInterviewRequest request, Guid key, CancellationToken cancellationToken);
}
