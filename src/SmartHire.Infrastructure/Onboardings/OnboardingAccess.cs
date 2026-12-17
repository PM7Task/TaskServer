using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Onboardings;

internal static class OnboardingAccess
{
    public static IQueryable<Onboarding> OnboardingsForCandidate(this SmartHireDbContext database, Guid userId) =>
        from onboarding in database.Set<Onboarding>().AsNoTracking()
        join application in database.ApplicationsForCandidate(userId)
            on new { onboarding.OrganizationId, Id = onboarding.ApplicationId } equals new { application.OrganizationId, application.Id }
        join response in database.Set<StoredOfferResponse>()
            on new { onboarding.OrganizationId, onboarding.OfferId } equals new { response.OrganizationId, response.OfferId }
        join delivery in database.Set<StoredOfferDelivery>()
            on new { response.OrganizationId, response.OfferId, response.Revision }
            equals new { delivery.OrganizationId, delivery.OfferId, delivery.Revision }
        where response.Decision == OfferDecision.Accept && delivery.RecipientUserId == userId
        select onboarding;

    public static IQueryable<Onboarding> OnboardingsForStaff(this SmartHireDbContext database, SessionActor actor)
    {
        var applications = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));
        return database.Set<Onboarding>().AsNoTracking().Where(row => applications.Any(application =>
            application.OrganizationId == row.OrganizationId && application.Id == row.ApplicationId));
    }
}
