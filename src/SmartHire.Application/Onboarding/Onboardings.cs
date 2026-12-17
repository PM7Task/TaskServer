using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Onboarding;

namespace SmartHire.Application.Onboarding;

public sealed record OnboardingQuery(PageRequest Page, OnboardingStatus? Status, string? Search, bool EarliestFirst);

public sealed record StaffOnboarding(Guid Id, Guid ApplicationId, Guid OfferId, string VacancyTitle, DateOnly StartDate,
    OnboardingStatus Status, int Version, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<OnboardingContactResponse> Contacts { get; init; } = [];
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? NoShowAt { get; init; }
    public string? NoShowReason { get; init; }
}

public sealed record CandidateOnboarding(Guid Id, Guid ApplicationId, string VacancyTitle, DateOnly StartDate,
    OnboardingStatus Status, DateTimeOffset CreatedAt)
{
    public IReadOnlyList<OnboardingContactResponse> Contacts { get; init; } = [];
    public DateTimeOffset? StartedAt { get; init; }
}

public sealed record OnboardingContactResponse(string Name, string? Email, string? Phone);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnboardingContactRequest(
    [Required, StringLength(160), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Name,
    [EmailAddress, StringLength(254), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string? Email = null,
    [StringLength(40), RegularExpression(@"[+0-9() .-]+")] string? Phone = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateOnboardingRequest([Range(1, int.MaxValue)] int Version, DateOnly? StartDate = null,
    [MaxLength(5)] OnboardingContactRequest[]? Contacts = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OnboardingNoShowRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]*")] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmOnboardingStartRequest([Range(1, int.MaxValue)] int Version);

public interface IOnboardings
{
    Task<Result<PagedResult<StaffOnboarding>>> ListAsync(SessionActor actor, OnboardingQuery query, CancellationToken cancellationToken);
    Task<Result<StaffOnboarding>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateOnboarding>>> MineAsync(SessionActor actor, OnboardingQuery query, CancellationToken cancellationToken);
    Task<Result<StaffOnboarding>> UpdateAsync(SessionActor actor, Guid id, UpdateOnboardingRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOnboarding>> NoShowAsync(SessionActor actor, Guid id, OnboardingNoShowRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOnboarding>> StartAsync(SessionActor actor, Guid id, ConfirmOnboardingStartRequest request, CancellationToken cancellationToken);
}
