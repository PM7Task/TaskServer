using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Onboarding;

public enum OnboardingTemplateOwner { Hr, HiringManager }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnboardingTemplateItem(
    [Required, StringLength(250), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Title,
    [Required] OnboardingTemplateOwner? Owner, bool Required, [Range(-365, 365)] int? DueDaysFromStart);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnboardingTemplateDraft(
    [Required, StringLength(160), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Name,
    [Required, MinLength(1), MaxLength(50)] OnboardingTemplateItem[] Tasks);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateOnboardingTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] OnboardingTemplateDraft Draft);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplyOnboardingTemplateRequest(Guid TemplateId, [Range(1, int.MaxValue)] int TemplateVersion,
    [Range(1, int.MaxValue)] int OnboardingVersion);

public sealed record OnboardingTemplateSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);
public sealed record OnboardingTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, OnboardingTemplateDraft Draft);
public sealed record OnboardingTemplateResult(Guid TemplateId, int TemplateVersion, int OnboardingVersion, IReadOnlyList<OnboardingTaskDetail> Tasks);

public interface IOnboardingTemplates
{
    Task<Result<PagedResult<OnboardingTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, bool oldestFirst,
        CancellationToken cancellationToken);
    Task<Result<OnboardingTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<OnboardingTemplateDetail>> CreateAsync(SessionActor actor, OnboardingTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<OnboardingTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOnboardingTemplateRequest request,
        CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
