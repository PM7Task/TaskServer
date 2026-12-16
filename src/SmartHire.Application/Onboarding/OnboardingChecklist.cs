using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Onboarding;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateOnboardingTaskRequest(
    [Required, StringLength(250), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Title,
    Guid AssigneeMembershipId, bool Required, DateOnly? DueDate = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CompleteOnboardingTaskRequest([Range(1, int.MaxValue)] int Version, [Required] bool? Completed);

public sealed record OnboardingTaskDetail(Guid Id, Guid AssigneeMembershipId, string Title, bool Required, DateOnly? DueDate,
    DateTimeOffset CreatedAt, DateTimeOffset? CompletedAt, int Version);

public interface IOnboardingChecklist
{
    Task<Result<PagedResult<OnboardingTaskDetail>>> ListAsync(SessionActor actor, Guid id, PageRequest page, string? search,
        bool latestFirst, CancellationToken cancellationToken);
    Task<Result<OnboardingTaskDetail>> CreateAsync(SessionActor actor, Guid id, CreateOnboardingTaskRequest request,
        CancellationToken cancellationToken);
    Task<Result<OnboardingTaskDetail>> SetCompletionAsync(SessionActor actor, Guid id, Guid taskId, CompleteOnboardingTaskRequest request,
        CancellationToken cancellationToken);
    Task<Result<OnboardingTemplateResult>> ApplyTemplateAsync(SessionActor actor, Guid id, ApplyOnboardingTemplateRequest request,
        CancellationToken cancellationToken);
}
