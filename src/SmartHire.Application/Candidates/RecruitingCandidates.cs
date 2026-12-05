using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Candidates;

public enum CandidateOrigin { SelfApplied, StaffIntake }

public enum CandidateSort { Recent, Oldest, Name, NameDescending }

public sealed record RecruitingCandidateQuery(PageRequest Page, string? Search, Guid? VacancyId, ApplicationStage? Stage,
    CandidateOrigin? Origin, CandidateSort Sort);

public sealed record RecruitingCandidateCard(Guid Id, string DisplayName, CandidateOrigin Origin, DateTimeOffset CreatedAt,
    long ApplicationCount, DateTimeOffset? LastApplicationAt);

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
