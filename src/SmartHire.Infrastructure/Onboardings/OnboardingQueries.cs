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

internal sealed class OnboardingQueries(SmartHireDbContext database, AuthPersistence audit, TimeProvider clock) : IOnboardings
{
    public async Task<Result<PagedResult<StaffOnboarding>>> ListAsync(SessionActor actor, OnboardingQuery query,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<StaffOnboarding>>.Failure("forbidden");
        }

        var rows = ApplyQuery(StaffRows(actor), query).Select(row => new StaffOnboarding(row.Onboarding.Id,
            row.Onboarding.ApplicationId, row.Onboarding.OfferId, row.Application.VacancyTitle, row.Onboarding.StartDate, row.Onboarding.Status,
            row.Onboarding.Version, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray(),
            StartedAt = row.Onboarding.StartedAt,
            NoShowAt = row.Onboarding.NoShowAt,
            NoShowReason = row.Onboarding.NoShowReason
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
            row.Onboarding.ApplicationId, row.Application.VacancyTitle, row.Onboarding.StartDate, row.Onboarding.Status, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray(),
            StartedAt = row.Onboarding.StartedAt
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
        return await WriteAsync(actor, id, request.Version, "onboarding_details_updated", row =>
        {
            var onboarding = row.Onboarding;
            var changedContacts = contacts;
            if (changedContacts is not null && onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactDetails(contact.Name, contact.Email, contact.Phone)).SequenceEqual(changedContacts))
            {
                changedContacts = null;
            }

            if ((request.StartDate is null || onboarding.StartDate == request.StartDate) && changedContacts is null)
            {
                return Task.FromResult<string?>(null);
            }

            onboarding.UpdateDetails(request.StartDate, changedContacts);
            return Task.FromResult<string?>(null);
        }, cancellationToken);
    }

    public async Task<Result<StaffOnboarding>> NoShowAsync(SessionActor actor, Guid id, OnboardingNoShowRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return new Result<StaffOnboarding>.Failure("forbidden");
        }

        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 1000 || request.Reason.Contains('\0'))
        {
            return new Result<StaffOnboarding>.Failure("invalid_input");
        }

        return await WriteAsync(actor, id, request.Version, "onboarding_no_show", row =>
        {
            var onboarding = row.Onboarding;
            var now = clock.SubmissionTime();
            if (onboarding.StartDate > DateOnly.FromDateTime(now.UtcDateTime))
            {
                return Task.FromResult<string?>("invalid_transition");
            }

            onboarding.RecordNoShow(request.Reason.Trim(), now);
            return Task.FromResult<string?>(null);
        }, cancellationToken);
    }

    public Task<Result<StaffOnboarding>> StartAsync(SessionActor actor, Guid id, ConfirmOnboardingStartRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return Task.FromResult<Result<StaffOnboarding>>(new Result<StaffOnboarding>.Failure("forbidden"));
        }

        return WriteAsync(actor, id, request.Version, "onboarding_started", async row =>
        {
            var onboarding = row.Onboarding;
            var application = row.Application;
            var now = clock.SubmissionTime();
            if (!onboarding.CanConfirmStart || !application.CanWithdraw || onboarding.StartDate > DateOnly.FromDateTime(now.UtcDateTime)
                || now < onboarding.CreatedAt)
            {
                return "invalid_transition";
            }

            var targets = await ApplicationTransitions.ReadTargetsAsync(database, application, cancellationToken, hiredOnly: true);
            var target = targets.Count == 0 ? DefaultApplicationPipeline.Hired : targets[0];
            onboarding.ConfirmStart(now);
            application.ConfirmHire(target, now);
            database.AddApplicationEvent(application, ApplicationOutboxEvent.StageChanged);
            audit.AddEvent("application_stage_changed", true, actor.UserId, actor.SessionId, application.OrganizationId);
            return null;
        }, cancellationToken);
    }

    private async Task<Result<StaffOnboarding>> WriteAsync(SessionActor actor, Guid id, int version, string auditCode,
        Func<OnboardingRow, Task<string?>> change, CancellationToken cancellationToken)
    {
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

        if (row.Onboarding.Version != version)
        {
            return new Result<StaffOnboarding>.Failure("version_conflict");
        }

        if (!row.Onboarding.CanEditChecklist)
        {
            return new Result<StaffOnboarding>.Failure("invalid_transition");
        }

        if ((await change(row)) is { } error)
        {
            return new Result<StaffOnboarding>.Failure(error);
        }

        if (row.Onboarding.Version != version)
        {
            try
            {
                await audit.RecordAsync(auditCode, true, cancellationToken, actor.UserId, actor.SessionId, organization);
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
        new StaffOnboarding(row.Onboarding.Id, row.Onboarding.ApplicationId, row.Onboarding.OfferId, row.Application.VacancyTitle, row.Onboarding.StartDate,
            row.Onboarding.Status, row.Onboarding.Version, row.Onboarding.CreatedAt)
        {
            Contacts = row.Onboarding.Contacts.OrderBy(contact => contact.Position)
                .Select(contact => new OnboardingContactResponse(contact.Name, contact.Email, contact.Phone)).ToArray(),
            StartedAt = row.Onboarding.StartedAt,
            NoShowAt = row.Onboarding.NoShowAt,
            NoShowReason = row.Onboarding.NoShowReason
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
        select new OnboardingRow { Onboarding = onboarding, Application = application };

    private static IQueryable<OnboardingRow> ApplyQuery(IQueryable<OnboardingRow> rows, OnboardingQuery query)
    {
        if (query.Status is OnboardingStatus status)
        {
            rows = rows.Where(row => row.Onboarding.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Application.VacancyTitle, pattern, "\\"));
        }

        var sorted = query.EarliestFirst ? rows.OrderBy(row => row.Onboarding.StartDate) : rows.OrderByDescending(row => row.Onboarding.StartDate);
        return sorted.ThenBy(row => row.Onboarding.Id);
    }

    private sealed class OnboardingRow
    {
        public required Onboarding Onboarding { get; init; }
        public required CandidateApplication Application { get; init; }
    }
}
