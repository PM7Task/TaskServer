using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplyForVacancyRequest(Guid VacancyId, Guid? PublicationId = null, Guid? CandidateId = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WithdrawApplicationRequest([Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CandidateApplicationDetail(Guid Id, Guid VacancyId, string VacancyTitle, Guid StageId,
    ApplicationStage CanonicalStage, string? StatusReason, int Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    string[] AllowedActions);

public sealed record CandidateApplicationEvent(int Version, Guid StageId, ApplicationStage CanonicalStage, string? StatusReason,
    DateTimeOffset OccurredAt);

public sealed record CandidateApplicationQuery(PageRequest Page, ApplicationStage? Stage, string? Search, bool OldestFirst);

public interface ICandidateApplications
{
    Task<Result<CandidateApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateApplicationDetail>>> ListAsync(SessionActor actor, CandidateApplicationQuery query,
        CancellationToken cancellationToken);
    Task<Result<CandidateApplicationDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken);
    Task<Result<CandidateApplicationDetail>> WithdrawAsync(SessionActor actor, Guid id, WithdrawApplicationRequest request,
        CancellationToken cancellationToken);
}
