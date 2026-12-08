using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Offers;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Common;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Offers;

internal sealed class Offers(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IOffers
{
    public async Task<Result<PagedResult<StaffOfferDetail>>> ListAsync(SessionActor actor, OfferQuery query, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure<PagedResult<StaffOfferDetail>>("forbidden");
        }

        var offers = Visible(actor);
        if (query.ApplicationId is Guid applicationId)
        {
            offers = offers.Where(row => row.ApplicationId == applicationId);
        }

        if (query.Status is OfferStatus status)
        {
            offers = offers.Where(row => row.Status == status);
        }

        var rows = CurrentRevisions(actor, offers);
        var ordered = query.OldestFirst ? rows.OrderBy(row => row.Offer.UpdatedAt) : rows.OrderByDescending(row => row.Offer.UpdatedAt);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Offer.Id), query.Page, cancellationToken);
        return new Result<PagedResult<StaffOfferDetail>>.Success(new(page.Items.Select(row =>
            ToDetail(row.Offer, row.Revision, actor, row.IsActiveApplication)).ToArray(), page.Page, page.PageSize, page.Total));
    }

    public async Task<Result<StaffOfferDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure<StaffOfferDetail>(actor.Role == UserRole.Candidate ? "not_found" : "forbidden");
        }

        var row = await CurrentRevisions(actor, Visible(actor).Where(row => row.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return row is null ? Failure<StaffOfferDetail>("not_found")
            : new Result<StaffOfferDetail>.Success(ToDetail(row.Offer, row.Revision, actor, row.IsActiveApplication));
    }

    public async Task<Result<PagedResult<OfferRevisionDetail>>> ReadVersionsAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure<PagedResult<OfferRevisionDetail>>(actor.Role == UserRole.Candidate ? "not_found" : "forbidden");
        }

        var offer = await Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (offer is null)
        {
            return Failure<PagedResult<OfferRevisionDetail>>("not_found");
        }

        var revisions = await DatabasePaging.ReadAsync(Revisions(offer).OrderByDescending(row => row.Revision), page, cancellationToken);
        return new Result<PagedResult<OfferRevisionDetail>>.Success(new(revisions.Items.Select(row => new OfferRevisionDetail(
            row.Revision, row.CompensationMinor, row.Currency, row.Conditions, row.StartDate, row.ExpiresAt, row.CreatedAt, row.AuthorMembershipId,
            TemplateReference(row))).ToArray(), revisions.Page, revisions.PageSize, revisions.Total));
    }

    public async Task<Result<StaffOfferDetail>> CreateAsync(SessionActor actor, CreateOfferRequest request, Guid key, CancellationToken cancellationToken)
    {
        if (!CanManage(actor))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        if (key == Guid.Empty || request.ApplicationId == Guid.Empty || request.Template is { Id: var templateId } && templateId == Guid.Empty
            || request.Template is null && request.Terms is null)
        {
            return Failure<StaffOfferDetail>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organization, cancellationToken))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        var application = await VisibleApplications(actor).SingleOrDefaultAsync(row => row.Id == request.ApplicationId, cancellationToken);
        if (application is null)
        {
            return Failure<StaffOfferDetail>("not_found");
        }

        var expiresAt = NormalizeTime(request.ExpiresAt);
        var normalized = request with
        {
            ExpiresAt = expiresAt,
            Terms = request.Terms is { } supplied ? supplied with { Conditions = supplied.Conditions.Trim() } : null
        };
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(normalized)));
        var receipts = database.Set<OfferDraftReceipt>().Where(row => row.OrganizationId == organization);
        var receiptTime = clock.SubmissionTime();
        await receipts.Where(row => row.ExpiresAt <= receiptTime).ExecuteDeleteAsync(cancellationToken);
        var prior = await receipts.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == actor.UserId && row.Key == key, cancellationToken);
        if (prior is not null)
        {
            if (prior.RequestHash != fingerprint)
            {
                return Failure<StaffOfferDetail>("idempotency_conflict");
            }

            var original = await database.Set<OfferRevision>().AsNoTracking().SingleAsync(row =>
                row.OrganizationId == organization && row.OfferId == prior.OfferId && row.Revision == 1, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Result<StaffOfferDetail>.Success(DraftReceipt(application.Id, original));
        }

        if (!application.CanWithdraw)
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        OfferTemplateVersion? template = null;
        if (request.Template is { } reference)
        {
            template = await OfferTemplates.FindActiveRevisionAsync(database, organization, reference.Id, reference.Version, cancellationToken);
            if (template is null)
            {
                return Failure<StaffOfferDetail>("not_found");
            }
        }

        var now = clock.SubmissionTime();
        if (!ValidDates(request.StartDate, expiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_input");
        }

        var terms = request.Terms ?? new OfferTermsRequest(template!.CompensationMinor, template.Currency, template.Conditions);
        var offer = new Offer(Guid.NewGuid(), organization, application.Id, now);
        var revision = NewRevision(offer, request.StartDate, expiresAt, terms, actor.MembershipId!.Value, request.Template);
        database.Add(offer);
        database.Add(revision);
        database.Add(new OfferDraftReceipt(organization, actor.UserId, key, offer.Id, fingerprint, now.AddHours(24)));
        try
        {
            await audit.RecordAsync("offer_draft_created", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: OfferConfiguration.CurrentOfferIndex })
        {
            return Failure<StaffOfferDetail>("offer_exists");
        }

        return new Result<StaffOfferDetail>.Success(DraftReceipt(application.Id, revision));
    }

    public async Task<Result<StaffOfferDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOfferRequest request,
        CancellationToken cancellationToken)
    {
        if (!CanManage(actor))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organization, cancellationToken))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        var offer = await Visible(actor).AsTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (offer is null)
        {
            return Failure<StaffOfferDetail>("not_found");
        }

        if (offer.Version != request.Version)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        if (offer.Status != OfferStatus.Draft || !await VisibleApplications(actor).ActiveApplications().AnyAsync(row => row.Id == offer.ApplicationId,
            cancellationToken))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        var current = await Revisions(offer).SingleAsync(row => row.Revision == offer.Revision, cancellationToken);
        var expiresAt = NormalizeTime(request.ExpiresAt);
        var now = clock.SubmissionTime();
        if (!ValidDates(request.StartDate, expiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_input");
        }

        var terms = request.Terms ?? new OfferTermsRequest(current.CompensationMinor, current.Currency, current.Conditions);
        offer.ReviseDraft(now);
        var revision = NewRevision(offer, request.StartDate, expiresAt, terms, actor.MembershipId!.Value, TemplateReference(current));
        database.Add(revision);
        try
        {
            await audit.RecordAsync("offer_draft_revised", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        return new Result<StaffOfferDetail>.Success(ToDetail(offer, revision, actor, true));
    }

    private IQueryable<CurrentOffer> CurrentRevisions(SessionActor actor, IQueryable<Offer> offers)
    {
        var activeApplications = VisibleApplications(actor).ActiveApplications();
        return from offer in offers
               join revision in database.Set<OfferRevision>().AsNoTracking() on new { offer.OrganizationId, OfferId = offer.Id, offer.Revision }
                   equals new { revision.OrganizationId, revision.OfferId, revision.Revision }
               select new CurrentOffer
               {
                   Offer = offer,
                   Revision = revision,
                   IsActiveApplication = activeApplications.Any(row => row.Id == offer.ApplicationId)
               };
    }

    private IQueryable<CandidateApplication> VisibleApplications(SessionActor actor) =>
        database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));

    private IQueryable<Offer> Visible(SessionActor actor)
    {
        var applications = VisibleApplications(actor);
        return database.Set<Offer>().AsNoTracking().Where(row =>
            applications.Any(application => application.OrganizationId == row.OrganizationId && application.Id == row.ApplicationId));
    }

    private IQueryable<OfferRevision> Revisions(Offer offer) => database.Set<OfferRevision>().AsNoTracking()
        .Where(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id && row.Revision <= offer.Revision);

    private async Task<bool> LockContextAsync(SessionActor actor, Guid organization, CancellationToken cancellationToken) =>
        await database.LockOrganizationAsync(organization, cancellationToken) is not null
        && await database.VacancyMembershipStillActiveAsync(actor, cancellationToken);

    private static OfferRevision NewRevision(Offer offer, DateOnly startDate, DateTimeOffset? expiresAt, OfferTermsRequest terms, Guid author,
        OfferTemplateReference? template) => new(offer, new Money(terms.CompensationMinor, terms.Currency), terms.Conditions, startDate,
            expiresAt, author, template?.Id, template?.Version);

    private static StaffOfferDetail ToDetail(Offer offer, OfferRevision revision, SessionActor actor, bool activeApplication) =>
        new(offer.Id, offer.ApplicationId, offer.Version, offer.Revision, offer.Status, revision.CompensationMinor, revision.Currency,
            revision.Conditions, revision.StartDate, revision.ExpiresAt,
            CanManage(actor) && activeApplication && offer.Status == OfferStatus.Draft ? ["editDraft"] : [], TemplateReference(revision));

    private static StaffOfferDetail DraftReceipt(Guid applicationId, OfferRevision revision) =>
        new(revision.OfferId, applicationId, 1, 1, OfferStatus.Draft, revision.CompensationMinor, revision.Currency,
            revision.Conditions, revision.StartDate, revision.ExpiresAt, ["editDraft"], TemplateReference(revision));

    private static OfferTemplateReference? TemplateReference(OfferRevision revision) => revision.TemplateId is Guid id
        ? new OfferTemplateReference(id, revision.TemplateVersion!.Value) : null;

    private static DateTimeOffset? NormalizeTime(DateTimeOffset? value) => value is DateTimeOffset date
        ? new DateTimeOffset(date.UtcTicks - date.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero) : null;

    private static bool ValidDates(DateOnly start, DateTimeOffset? expires, DateTimeOffset now) =>
        start >= DateOnly.FromDateTime(now.UtcDateTime) && (expires is null || expires > now);

    private static bool CanManage(SessionActor actor) => actor.Role == UserRole.Hr && actor.CanReadVacancies();

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);

    private sealed class CurrentOffer
    {
        public required Offer Offer { get; init; }
        public required OfferRevision Revision { get; init; }
        public bool IsActiveApplication { get; init; }
    }
}
