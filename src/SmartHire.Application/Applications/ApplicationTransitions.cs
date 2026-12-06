using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TransitionApplicationRequest(Guid StageId, [Range(1, int.MaxValue)] int Version,
    [StringLength(1000), RegularExpression(@"[^\x00]*")] string? Reason = null);

public sealed record ApplicationTransitionReceipt(Guid Id, Guid StageId, ApplicationStage CanonicalStage, string? StatusReason,
    int Version, DateTimeOffset UpdatedAt, DateTimeOffset? StageDueAt, UserRole? StageAssigneeRole);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BulkApplicationTransitionItem(Guid ApplicationId, Guid StageId, int Version, string? Reason = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BulkApplicationTransitionRequest([Required, MinLength(1), MaxLength(50)] BulkApplicationTransitionItem[] Items);

public sealed record BulkApplicationTransitionOutcome(Guid ApplicationId, string? Code, ApplicationTransitionReceipt? Transition);

public sealed record BulkApplicationTransitionReceipt(IReadOnlyList<BulkApplicationTransitionOutcome> Items);

public interface IApplicationTransitions
{
    Task<Result<ApplicationTransitionReceipt>> TransitionAsync(SessionActor actor, Guid id, TransitionApplicationRequest request,
        CancellationToken cancellationToken);

    Task<Result<BulkApplicationTransitionReceipt>> BulkTransitionAsync(SessionActor actor, BulkApplicationTransitionRequest request, Guid key,
        CancellationToken cancellationToken);
}
