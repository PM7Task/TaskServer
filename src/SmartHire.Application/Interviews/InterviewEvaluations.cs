using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Interviews;

namespace SmartHire.Application.Interviews;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationCriterionScore(Guid CriterionId, [Range(1, 5)] int Score);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record EvaluationDraft([Required, MaxLength(30)] EvaluationCriterionScore[] CriteriaScores,
    [StringLength(2000)] string? Comment);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateEvaluationRequest([Range(1, int.MaxValue)] int Version, [Required] EvaluationDraft Draft,
    [StringLength(2000)] string? RevisionReason = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SubmitEvaluationRequest([Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CloseEvaluationRoundRequest([Range(1, int.MaxValue)] int Version, [Required] InterviewRoundDecision? Decision,
    [Required, StringLength(2000)] string Reason, [StringLength(2000)] string? OverrideReason = null);

public sealed record Evaluation(Guid Id, Guid InterviewId, Guid EvaluatorMembershipId, EvaluationCriterionScore[] CriteriaScores,
    string? Comment, EvaluationStatus Status, int Version);

public sealed record EvaluationRoundOutcome(InterviewRoundDecision Decision, string Reason, string? OverrideReason,
    Guid[] MissingEvaluatorMembershipIds, DateTimeOffset ClosedAt);

public sealed record InterviewEvaluationSummary(Guid InterviewId, int? PlanVersion, int Version, EvaluationRoundOutcome? Outcome,
    Evaluation[] Items);

public interface IInterviewEvaluations
{
    Task<Result<InterviewEvaluationSummary>> ListAsync(SessionActor actor, Guid interviewId, CancellationToken cancellationToken);
    Task<Result<Evaluation>> CreateAsync(SessionActor actor, Guid interviewId, EvaluationDraft request, CancellationToken cancellationToken);
    Task<Result<Evaluation>> UpdateAsync(SessionActor actor, Guid interviewId, Guid evaluationId, UpdateEvaluationRequest request,
        CancellationToken cancellationToken);
    Task<Result<Evaluation>> SubmitAsync(SessionActor actor, Guid interviewId, Guid evaluationId, SubmitEvaluationRequest request,
        CancellationToken cancellationToken);
    Task<Result<InterviewEvaluationSummary>> CloseAsync(SessionActor actor, Guid interviewId, CloseEvaluationRoundRequest request,
        CancellationToken cancellationToken);
}
