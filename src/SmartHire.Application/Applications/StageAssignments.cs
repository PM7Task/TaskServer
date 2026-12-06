using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignApplicationStageRequest([Range(1, int.MaxValue)] int Version, [property: JsonRequired] Guid? MembershipId,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

public sealed record StageAssignmentReceipt(Guid ApplicationId, Guid StageId, int Version, UserRole Role, Guid? MembershipId,
    DateTimeOffset UpdatedAt);

public sealed record StageAssignmentEvent(int Version, Guid StageId, Guid ChangedByMembershipId, Guid? PreviousMembershipId, Guid? MembershipId,
    string Reason, DateTimeOffset OccurredAt);

public interface IStageAssignments
{
    Task<Result<StageAssignmentReceipt>> AssignAsync(SessionActor actor, Guid id, AssignApplicationStageRequest request, CancellationToken cancellationToken);
    Task<Result<PagedResult<StageAssignmentEvent>>> HistoryAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken);
}
