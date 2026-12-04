using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Applications;

public sealed record StaffApplicationDetail(Guid Id, Guid VacancyId, string VacancyTitle, Guid CandidateId, string CandidateDisplayName,
    Guid? PublicationId, Guid StageId, ApplicationStage CanonicalStage, string? StatusReason, int Version,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string[] AllowedActions);

public sealed record StaffApplicationQuery(PageRequest Page, Guid? VacancyId, ApplicationStage? Stage, string? Search, bool OldestFirst);

public interface IStaffApplications
{
    Task<Result<PagedResult<StaffApplicationDetail>>> ListAsync(SessionActor actor, StaffApplicationQuery query, CancellationToken cancellationToken);
    Task<Result<StaffApplicationDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken);
}
