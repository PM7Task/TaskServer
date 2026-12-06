using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Applications;

public sealed record StaffApplicationDetail(Guid Id, Guid VacancyId, string VacancyTitle, Guid CandidateId, string CandidateDisplayName,
    Guid? PublicationId, Guid StageId, ApplicationStage CanonicalStage, string? StatusReason, int Version,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string[] AllowedActions, DateTimeOffset? StageDueAt = null,
    UserRole? StageAssigneeRole = null, string? RejectionReason = null, IReadOnlyList<PipelineStageDefinition>? TransitionTargets = null,
    bool Shortlisted = false, IReadOnlyList<PipelineStageDefinition>? DecisionTargets = null, string? ShortlistReason = null,
    Guid? StageAssigneeMembershipId = null);

public sealed record StaffApplicationQuery(PageRequest Page, Guid? VacancyId, ApplicationStage? Stage, string? Search, bool OldestFirst,
    bool Shortlisted = false);

public interface IStaffApplications
{
    Task<Result<PagedResult<StaffApplicationDetail>>> ListAsync(SessionActor actor, StaffApplicationQuery query, CancellationToken cancellationToken);
    Task<Result<StaffApplicationDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken);
}
