using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Candidates;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CandidateSegmentFilters(
    [StringLength(128), RegularExpression(@"[^\x00]*")] string? Search = null, Guid? VacancyId = null,
    ApplicationStage? Stage = null, CandidateOrigin? Origin = null,
    [StringLength(64), RegularExpression(@"[^\x00-\x1F\x7F]*")] string? Tag = null, bool? InReserve = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateCandidateSegmentRequest([Required, StringLength(120), RegularExpression(@"[^\x00-\x1F\x7F]+")] string Name,
    [Required] CandidateSegmentFilters Filters);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateCandidateSegmentRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(120), RegularExpression(@"[^\x00-\x1F\x7F]+")] string Name, [Required] CandidateSegmentFilters Filters);

public sealed record CandidateSegmentDetail(Guid Id, string Name, CandidateSegmentFilters Filters, int Version, DateTimeOffset UpdatedAt);

public interface ICandidateSegments
{
    Task<Result<PagedResult<CandidateSegmentDetail>>> ListAsync(SessionActor actor, PageRequest page, string? search, CancellationToken cancellationToken);
    Task<Result<CandidateSegmentDetail>> CreateAsync(SessionActor actor, CreateCandidateSegmentRequest request, CancellationToken cancellationToken);
    Task<Result<CandidateSegmentDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateCandidateSegmentRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
    Task<Result<PagedResult<RecruitingCandidateCard>>> ResultsAsync(SessionActor actor, Guid id, PageRequest page, CandidateSort sort,
        CancellationToken cancellationToken);
}
