using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Offers;

internal sealed class OfferResponseNotifier(SmartHireDbContext database, TimeProvider clock)
{
    internal async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var claimed = await database.Set<StoredOfferResponse>().FromSqlRaw("""
            SELECT * FROM offer_responses WHERE notified_at IS NULL
            ORDER BY responded_at, offer_id
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToArrayAsync(cancellationToken);
        var response = claimed.SingleOrDefault();
        if (response is null)
        {
            return false;
        }

        var recipient = await (from offer in database.Set<Offer>().AsNoTracking()
                               join application in database.Set<CandidateApplication>().AsNoTracking()
                                   on new { offer.OrganizationId, Id = offer.ApplicationId } equals new { application.OrganizationId, application.Id }
                               join vacancy in database.Set<Vacancy>().AsNoTracking()
                                   on new { application.OrganizationId, Id = application.VacancyId } equals new { vacancy.OrganizationId, vacancy.Id }
                               join member in database.Memberships.AsNoTracking()
                                   on new { vacancy.OrganizationId, Id = vacancy.RecruiterMembershipId }
                                   equals new { member.OrganizationId, Id = (Guid?)member.Id }
                               where offer.OrganizationId == response.OrganizationId && offer.Id == response.OfferId
                               select new { member.Id, member.UserId, vacancy.DepartmentId, ApplicationId = application.Id, application.CanonicalStage })
            .SingleOrDefaultAsync(cancellationToken);
        if (recipient is not null && await database.AssignmentAppliesAsync(response.OrganizationId, recipient.DepartmentId, recipient.Id, UserRole.Hr,
            cancellationToken))
        {
            database.Add(new StoredApplicationNotification(Guid.NewGuid(), response.OrganizationId, recipient.ApplicationId, recipient.UserId, recipient.Id,
                ApplicationNotificationType.OfferResponded, recipient.CanonicalStage, response.RespondedAt));
        }

        response.NotifiedAt = clock.SubmissionTime();
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
