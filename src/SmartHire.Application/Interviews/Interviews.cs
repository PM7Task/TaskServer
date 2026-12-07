using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Interviews;

namespace SmartHire.Application.Interviews;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ScheduleInterviewRequest(Guid ApplicationId, DateTimeOffset? StartAt, DateTimeOffset? EndAt,
    [Required] InterviewMode? Mode, [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string LocationOrJoinUrl,
    [Required, MinLength(1), MaxLength(10)] Guid[] InterviewerMembershipIds);

public sealed record InterviewDetail(Guid Id, Guid ApplicationId, DateTimeOffset? StartAt, DateTimeOffset? EndAt, InterviewStatus Status,
    InterviewMode Mode, string LocationOrJoinUrl, int Version, string[] AllowedActions);

public sealed record StaffInterviewDetail(Guid Id, Guid ApplicationId, DateTimeOffset? StartAt, DateTimeOffset? EndAt, InterviewStatus Status,
    InterviewMode Mode, string LocationOrJoinUrl, int Version, string[] AllowedActions, Guid[] InterviewerMembershipIds,
    string? NoShowReason = null);

public sealed record InterviewQuery(PageRequest Page, DateTimeOffset? From, DateTimeOffset? To);

public interface IInterviews
{
    Task<Result<StaffInterviewDetail>> ScheduleAsync(SessionActor actor, ScheduleInterviewRequest request, CancellationToken cancellationToken);
    Task<Result<PagedResult<InterviewDetail>>> ListAsync(SessionActor actor, InterviewQuery query, bool candidateView, CancellationToken cancellationToken);
    Task<Result<InterviewDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<StaffInterviewDetail>> GetStaffDetailAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
}
