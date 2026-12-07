using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Interviews;

namespace SmartHire.Application.Interviews;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmInterviewRequest([Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CompleteInterviewRequest([Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InterviewNoShowRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelInterviewRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RescheduleInterviewRequest([Range(1, int.MaxValue)] int Version, DateTimeOffset StartAt, DateTimeOffset EndAt,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

public sealed record InterviewLifecycleReceipt(Guid Id, InterviewStatus Status, int Version, DateTimeOffset? StartAt, DateTimeOffset? EndAt);

public interface IInterviewLifecycle
{
    Task<Result<InterviewLifecycleReceipt>> CompleteAsync(SessionActor actor, Guid id, CompleteInterviewRequest request, CancellationToken cancellationToken);
    Task<Result<InterviewLifecycleReceipt>> NoShowAsync(SessionActor actor, Guid id, InterviewNoShowRequest request, CancellationToken cancellationToken);
    Task<Result<InterviewLifecycleReceipt>> ConfirmAsync(SessionActor actor, Guid id, ConfirmInterviewRequest request, CancellationToken cancellationToken);
    Task<Result<InterviewLifecycleReceipt>> CancelAsync(SessionActor actor, Guid id, CancelInterviewRequest request, CancellationToken cancellationToken);
    Task<Result<InterviewLifecycleReceipt>> RescheduleAsync(SessionActor actor, Guid id, RescheduleInterviewRequest request, CancellationToken cancellationToken);
}
