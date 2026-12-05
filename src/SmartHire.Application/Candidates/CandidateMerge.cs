using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Candidates;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MergeCandidatesRequest(Guid SourceId, Guid TargetId, [Range(1, int.MaxValue)] int SourceVersion,
    [Range(1, int.MaxValue)] int TargetVersion, [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

public sealed record CandidateMergeReceipt(Guid MergeId, Guid SourceId, Guid TargetId, int TargetVersion, int ApplicationsMoved,
    DateTimeOffset OccurredAt);

public interface ICandidateMerge
{
    Task<Result<CandidateMergeReceipt>> MergeAsync(SessionActor actor, MergeCandidatesRequest request, CancellationToken cancellationToken);
}
