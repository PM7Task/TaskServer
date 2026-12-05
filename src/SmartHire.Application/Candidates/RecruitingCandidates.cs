using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Candidates;

public enum CandidateOrigin { SelfApplied, StaffIntake }

public enum CandidateSort { Recent, Oldest, Name, NameDescending }

public sealed record RecruitingCandidateQuery(PageRequest Page, string? Search, Guid? VacancyId, ApplicationStage? Stage,
    CandidateOrigin? Origin, CandidateSort Sort, string? Tag, bool? InReserve);

public sealed record RecruitingCandidateTag(Guid Id, string Name);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AddRecruitingCandidateTagRequest([Required, StringLength(64), RegularExpression(@"[^\x00-\x1F\x7F]+")] string Name);

public sealed record RecruitingCandidateCard(Guid Id, string DisplayName, CandidateOrigin Origin, DateTimeOffset CreatedAt,
    long ApplicationCount, DateTimeOffset? LastApplicationAt, bool InReserve, RecruitingCandidateTag[] Tags, int Version);

public sealed record RecruitingCandidateTimelineEntry(Guid ApplicationId, Guid VacancyId, string VacancyTitle, int Version, Guid StageId,
    ApplicationStage CanonicalStage, string? StatusReason, DateTimeOffset OccurredAt);

public interface IRecruitingCandidates
{
    Task<Result<PagedResult<RecruitingCandidateCard>>> ListAsync(SessionActor actor, RecruitingCandidateQuery query,
        CancellationToken cancellationToken);
    Task<Result<RecruitingCandidateCard>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<RecruitingCandidateTimelineEntry>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken);
}
public interface ICandidateClassification
{
    Task<Result<RecruitingCandidateTag>> AddTagAsync(SessionActor actor, Guid id, AddRecruitingCandidateTagRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> RemoveTagAsync(SessionActor actor, Guid id, Guid tagId, CancellationToken cancellationToken);
    Task<Result<bool>> SetReserveAsync(SessionActor actor, Guid id, bool inReserve, CancellationToken cancellationToken);
}
