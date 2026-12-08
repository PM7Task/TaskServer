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

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentAnswer(Guid QuestionId, [StringLength(8000)] string? Text, [MaxLength(12)] Guid[]? OptionIds);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitAssessmentRequest([Range(1, int.MaxValue)] int Version, [Required, MaxLength(30)] AssessmentAnswer[] Answers);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentScoreInput(Guid CriterionId, [property: JsonRequired][Range(0, 100)] int Score);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviewAssessmentRequest([Range(1, int.MaxValue)] int Version,
    [Required, MinLength(1), MaxLength(30)] AssessmentScoreInput[] Scores,
    [Required, StringLength(2000), RegularExpression(@"[^\x00]+")] string Comment);

public sealed record AssessmentSummary(Guid Id, Guid ApplicationId, string Title, AssessmentType Type, DateTimeOffset AssignedAt,
    DateTimeOffset DueAt, AssessmentStatus Status, int Version, DateTimeOffset? SubmittedAt = null);

public sealed record CandidateAssessmentDetail(AssessmentSummary Assessment, string Instructions, AssessmentQuestion[] Questions,
    AssessmentAnswer[]? Answers = null);

public sealed record StaffAssessmentDetail(AssessmentSummary Assessment, Guid TemplateId, int TemplateVersion, string Instructions,
    AssessmentQuestion[] Questions, AssessmentCriterion[] Criteria, string? CancellationReason, AssessmentAnswer[]? Answers = null,
    AssessmentReview? Review = null);

public sealed record AssessmentScore(Guid CriterionId, int Score, int MaxScore);
public sealed record AssessmentReview(DateTimeOffset ReviewedAt, string Comment, AssessmentScore[] Scores);

public sealed record AssessmentQuery(PageRequest Page, Guid? ApplicationId, AssessmentStatus? Status, string? Search, bool LatestDeadlineFirst);

public interface IAssessments
{
    Task<Result<PagedResult<AssessmentSummary>>> ListAsync(SessionActor actor, AssessmentQuery query, bool candidateView,
        CancellationToken cancellationToken);
    Task<Result<CandidateAssessmentDetail>> GetCandidateAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffAssessmentDetail>> GetStaffAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffAssessmentDetail>> AssignAsync(SessionActor actor, AssignAssessmentRequest request, CancellationToken cancellationToken);
    Task<Result<AssessmentSummary>> CancelAsync(SessionActor actor, Guid id, CancelAssessmentRequest request, CancellationToken cancellationToken);
    Task<Result<AssessmentSummary>> SubmitAsync(SessionActor actor, Guid id, SubmitAssessmentRequest request, CancellationToken cancellationToken);
    Task<Result<StaffAssessmentDetail>> ReviewAsync(SessionActor actor, Guid id, ReviewAssessmentRequest request, CancellationToken cancellationToken);
}
