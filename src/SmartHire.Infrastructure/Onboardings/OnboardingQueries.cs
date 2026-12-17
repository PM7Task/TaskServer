using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Onboarding;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Onboardings;

internal sealed class OnboardingQueries(SmartHireDbContext database, AuthPersistence audit) : IOnboardings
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
            row.Onboarding.Version, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray()
        });
        return new Result<PagedResult<StaffOnboarding>>.Success(await DatabasePaging.ReadAsync(rows, query.Page, cancellationToken));
    }

    public async Task<Result<StaffOnboarding>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<StaffOnboarding>.Failure("forbidden");
        }

        var row = await StaffRows(actor).SingleOrDefaultAsync(row => row.Onboarding.Id == id, cancellationToken);
        return row is null ? new Result<StaffOnboarding>.Failure("not_found") : StaffDetail(row);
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
            row.Onboarding.ApplicationId, row.VacancyTitle, row.Onboarding.StartDate, row.Onboarding.Status, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray()
        });
        return new Result<PagedResult<CandidateOnboarding>>.Success(await DatabasePaging.ReadAsync(rows, query.Page, cancellationToken));
    }

    public async Task<Result<StaffOnboarding>> UpdateAsync(SessionActor actor, Guid id, UpdateOnboardingRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return new Result<StaffOnboarding>.Failure("forbidden");
        }

        if ((request.StartDate is null && request.Contacts is null)
            || request.Contacts is { Length: > 5 }
            || request.Contacts?.Any(contact => contact is null || string.IsNullOrWhiteSpace(contact.Name)
                || (string.IsNullOrWhiteSpace(contact.Email) && string.IsNullOrWhiteSpace(contact.Phone))
                || (!string.IsNullOrWhiteSpace(contact.Phone) && !contact.Phone.Any(char.IsAsciiDigit))) == true)
        {
            return new Result<StaffOnboarding>.Failure("invalid_input");
        }

        var contacts = request.Contacts?.Select(contact =>
            new OnboardingContactDetails(contact.Name.Trim(), Normalize(contact.Email), Normalize(contact.Phone))).ToArray();
        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<StaffOnboarding>.Failure("forbidden");
        }

        var row = await StaffRows(actor).AsTracking().SingleOrDefaultAsync(item => item.Onboarding.Id == id, cancellationToken);
        if (row is null)
        {
            return new Result<StaffOnboarding>.Failure("not_found");
        }

        if (row.Onboarding.Version != request.Version)
        {
            return new Result<StaffOnboarding>.Failure("version_conflict");
        }

        if (!row.Onboarding.CanEditChecklist)
        {
            return new Result<StaffOnboarding>.Failure("invalid_transition");
        }

        if (contacts is not null && row.Onboarding.Contacts.OrderBy(contact => contact.Position)
            .Select(contact => new OnboardingContactDetails(contact.Name, contact.Email, contact.Phone)).SequenceEqual(contacts))
        {
            contacts = null;
        }

        if ((request.StartDate is not null && row.Onboarding.StartDate != request.StartDate) || contacts is not null)
        {
            row.Onboarding.UpdateDetails(request.StartDate, contacts);
            try
            {
                await audit.RecordAsync("onboarding_details_updated", true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new Result<StaffOnboarding>.Failure("version_conflict");
            }
        }

        return StaffDetail(row);
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<StaffOnboarding> StaffDetail(OnboardingRow row) => new Result<StaffOnboarding>.Success(
        new StaffOnboarding(row.Onboarding.Id, row.Onboarding.ApplicationId, row.Onboarding.OfferId, row.VacancyTitle, row.Onboarding.StartDate,
            row.Onboarding.Status, row.Onboarding.Version, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray()
        });

    private IQueryable<OnboardingRow> StaffRows(SessionActor actor)
    {
        var applications = database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));
        return Rows().Where(row => applications.Any(application => application.OrganizationId == row.Onboarding.OrganizationId
            && application.Id == row.Onboarding.ApplicationId));
    }

    private IQueryable<OnboardingRow> Rows() =>
        from onboarding in database.Set<Onboarding>().AsNoTracking().Include(row => row.Contacts)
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
