using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Onboarding;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Onboardings;

internal sealed class OnboardingQueries(SmartHireDbContext database) : IOnboardings
{
    public async Task<Result<PagedResult<StaffOnboarding>>> ListAsync(SessionActor actor, OnboardingQuery query,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<StaffOnboarding>>.Failure("forbidden");
        }

        var rows = ApplyQuery(StaffRows(actor), query).Select(row => new StaffOnboarding(row.Onboarding.Id,
            row.Onboarding.ApplicationId, row.Onboarding.OfferId, row.VacancyTitle, row.Onboarding.StartDate, row.Onboarding.Status,
            row.Onboarding.Version, row.Onboarding.CreatedAt));
        return new Result<PagedResult<StaffOnboarding>>.Success(await DatabasePaging.ReadAsync(rows, query.Page, cancellationToken));
    }

    public async Task<Result<StaffOnboarding>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<StaffOnboarding>.Failure("forbidden");
        }

        var row = await StaffRows(actor).SingleOrDefaultAsync(row => row.Onboarding.Id == id, cancellationToken);
        return row is null ? new Result<StaffOnboarding>.Failure("not_found") : new Result<StaffOnboarding>.Success(
            new(row.Onboarding.Id, row.Onboarding.ApplicationId, row.Onboarding.OfferId, row.VacancyTitle, row.Onboarding.StartDate,
                row.Onboarding.Status, row.Onboarding.Version, row.Onboarding.CreatedAt));
    }

    public async Task<Result<PagedResult<CandidateOnboarding>>> MineAsync(SessionActor actor, OnboardingQuery query,
        CancellationToken cancellationToken)
    {
        if (actor is not { Role: UserRole.Candidate, OrganizationId: null, MembershipId: null })
        {
            return new Result<PagedResult<CandidateOnboarding>>.Failure("forbidden");
        }

        var owned = from row in Rows()
                    join application in database.ApplicationsForCandidate(actor.UserId)
                        on new { row.Onboarding.OrganizationId, Id = row.Onboarding.ApplicationId }
                        equals new { application.OrganizationId, application.Id }
                    join response in database.Set<StoredOfferResponse>()
                        on new { row.Onboarding.OrganizationId, row.Onboarding.OfferId }
                        equals new { response.OrganizationId, response.OfferId }
                    join delivery in database.Set<StoredOfferDelivery>()
                        on new { response.OrganizationId, response.OfferId, response.Revision }
                        equals new { delivery.OrganizationId, delivery.OfferId, delivery.Revision }
                    where response.Decision == OfferDecision.Accept && delivery.RecipientUserId == actor.UserId
                    select row;
        var rows = ApplyQuery(owned, query).Select(row => new CandidateOnboarding(row.Onboarding.Id,
            row.Onboarding.ApplicationId, row.VacancyTitle, row.Onboarding.StartDate, row.Onboarding.Status, row.Onboarding.CreatedAt));
        return new Result<PagedResult<CandidateOnboarding>>.Success(await DatabasePaging.ReadAsync(rows, query.Page, cancellationToken));
    }

    private IQueryable<OnboardingRow> StaffRows(SessionActor actor)
    {
        var applications = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));
        return Rows().Where(row => applications.Any(application => application.OrganizationId == row.Onboarding.OrganizationId
            && application.Id == row.Onboarding.ApplicationId));
    }

    private IQueryable<OnboardingRow> Rows() =>
        from onboarding in database.Set<Onboarding>().AsNoTracking()
        join application in database.Set<CandidateApplication>().AsNoTracking()
            on new { onboarding.OrganizationId, Id = onboarding.ApplicationId } equals new { application.OrganizationId, application.Id }
        select new OnboardingRow { Onboarding = onboarding, VacancyTitle = application.VacancyTitle };

    private static IQueryable<OnboardingRow> ApplyQuery(IQueryable<OnboardingRow> rows, OnboardingQuery query)
    {
        if (query.Status is OnboardingStatus status)
        {
            rows = rows.Where(row => row.Onboarding.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.VacancyTitle, pattern, "\\"));
        }

        var sorted = query.EarliestFirst ? rows.OrderBy(row => row.Onboarding.StartDate) : rows.OrderByDescending(row => row.Onboarding.StartDate);
        return sorted.ThenBy(row => row.Onboarding.Id);
    }

    private sealed class OnboardingRow
    {
        public required Onboarding Onboarding { get; init; }
        public required string VacancyTitle { get; init; }
    }
}
