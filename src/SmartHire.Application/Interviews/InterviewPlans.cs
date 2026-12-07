using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Interviews;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InterviewCriterion(Guid Id, [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Required, MinLength(1), MaxLength(10)] Guid[] InterviewerMembershipIds);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record InterviewPlanDraft([Required, MaxLength(50)] string[] Questions,
    [Required, MaxLength(30)] InterviewCriterion[] Criteria);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateInterviewPlanRequest([Range(1, int.MaxValue)] int Version, [Required] InterviewPlanDraft Plan);

public sealed record StaffInterviewPlan(Guid InterviewId, int InterviewVersion, int? PlanVersion, string[] Questions, InterviewCriterion[] Criteria);

public sealed record InterviewerCriterion(Guid Id, string Name);

public sealed record InterviewerPlan(Guid InterviewId, int InterviewVersion, int? PlanVersion, string[] Questions, InterviewerCriterion[] Criteria);

public interface IInterviewPlans
{
    Task<Result<StaffInterviewPlan>> GetStaffAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<InterviewerPlan>> GetInterviewerAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffInterviewPlan>> UpdateAsync(SessionActor actor, Guid id, UpdateInterviewPlanRequest request, CancellationToken cancellationToken);
}
