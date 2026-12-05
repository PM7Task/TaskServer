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

public interface IApplicationTransitions
{
    Task<Result<ApplicationTransitionReceipt>> TransitionAsync(SessionActor actor, Guid id, TransitionApplicationRequest request,
        CancellationToken cancellationToken);
}
