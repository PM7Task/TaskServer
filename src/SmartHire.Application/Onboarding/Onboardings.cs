using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Onboarding;

namespace SmartHire.Application.Onboarding;

public sealed record OnboardingQuery(PageRequest Page, OnboardingStatus? Status, string? Search, bool EarliestFirst);

public sealed record StaffOnboarding(Guid Id, Guid ApplicationId, Guid OfferId, string VacancyTitle, DateOnly StartDate,
    OnboardingStatus Status, int Version, DateTimeOffset CreatedAt);

public sealed record CandidateOnboarding(Guid Id, Guid ApplicationId, string VacancyTitle, DateOnly StartDate,
    OnboardingStatus Status, DateTimeOffset CreatedAt);

public interface IOnboardings
{
    Task<Result<PagedResult<StaffOnboarding>>> ListAsync(SessionActor actor, OnboardingQuery query, CancellationToken cancellationToken);
    Task<Result<StaffOnboarding>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateOnboarding>>> MineAsync(SessionActor actor, OnboardingQuery query, CancellationToken cancellationToken);
}
