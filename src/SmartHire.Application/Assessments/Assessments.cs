using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;

namespace SmartHire.Application.Assessments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignAssessmentRequest(Guid ApplicationId, Guid TemplateId, [Range(1, int.MaxValue)] int TemplateVersion, DateTimeOffset DueAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CancelAssessmentRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

public sealed record AssessmentSummary(Guid Id, Guid ApplicationId, string Title, AssessmentType Type, DateTimeOffset AssignedAt,
    DateTimeOffset DueAt, AssessmentStatus Status, int Version);

public sealed record CandidateAssessmentDetail(AssessmentSummary Assessment, string Instructions, AssessmentQuestion[] Questions);

public sealed record StaffAssessmentDetail(AssessmentSummary Assessment, Guid TemplateId, int TemplateVersion, string Instructions,
    AssessmentQuestion[] Questions, AssessmentCriterion[] Criteria, string? CancellationReason);

public sealed record AssessmentQuery(PageRequest Page, Guid? ApplicationId, AssessmentStatus? Status, string? Search, bool LatestDeadlineFirst);

public interface IAssessments
{
    Task<Result<PagedResult<AssessmentSummary>>> ListAsync(SessionActor actor, AssessmentQuery query, bool candidateView,
        CancellationToken cancellationToken);
    Task<Result<CandidateAssessmentDetail>> GetCandidateAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffAssessmentDetail>> GetStaffAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffAssessmentDetail>> AssignAsync(SessionActor actor, AssignAssessmentRequest request, CancellationToken cancellationToken);
    Task<Result<AssessmentSummary>> CancelAsync(SessionActor actor, Guid id, CancelAssessmentRequest request, CancellationToken cancellationToken);
}
