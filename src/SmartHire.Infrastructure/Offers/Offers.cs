using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Offers;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Common;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Domain.Onboarding;
using SmartHire.Domain.Organizations;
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

        var now = clock.SubmissionTime();
        var rows = FilterStatus(CurrentRevisions(actor, offers), query.Status, now);
        var ordered = query.OldestFirst ? rows.OrderBy(row => row.Offer.UpdatedAt) : rows.OrderByDescending(row => row.Offer.UpdatedAt);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Offer.Id), query.Page, cancellationToken);
        return new Result<PagedResult<StaffOfferDetail>>.Success(new(page.Items.Select(row =>
            ToDetail(row.Offer, row.Revision, actor, row.IsActiveApplication, now, row.Approval, row.OwnApproval, row.SentAt, row.Response)).ToArray(),
            page.Page, page.PageSize, page.Total));
    }

    public async Task<Result<StaffOfferDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure<StaffOfferDetail>(actor.Role == UserRole.Candidate ? "not_found" : "forbidden");
        }

        var row = await CurrentRevisions(actor, Visible(actor).Where(row => row.Id == id)).SingleOrDefaultAsync(cancellationToken);
        return row is null ? Failure<StaffOfferDetail>("not_found")
            : new Result<StaffOfferDetail>.Success(ToDetail(row.Offer, row.Revision, actor, row.IsActiveApplication, clock.SubmissionTime(),
                row.Approval, row.OwnApproval, row.SentAt, row.Response));
    }

    public async Task<Result<PagedResult<CandidateOfferDetail>>> ListCandidateAsync(SessionActor actor, OfferQuery query,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure<PagedResult<CandidateOfferDetail>>("forbidden");
        }

        var now = clock.SubmissionTime();
        var rows = FilterStatus(CandidateOffers(actor), query.Status, now);
        if (query.ApplicationId is Guid applicationId)
        {
            rows = rows.Where(row => row.Offer.ApplicationId == applicationId);
        }

        var ordered = query.OldestFirst ? rows.OrderBy(row => row.Offer.UpdatedAt) : rows.OrderByDescending(row => row.Offer.UpdatedAt);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Offer.Id), query.Page, cancellationToken);
        return new Result<PagedResult<CandidateOfferDetail>>.Success(new(page.Items.Select(row => ToCandidate(row, now)).ToArray(),
            page.Page, page.PageSize, page.Total));
    }

    public async Task<Result<CandidateOfferDetail>> GetCandidateAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure<CandidateOfferDetail>("forbidden");
        }

        var row = await CandidateOffers(actor).SingleOrDefaultAsync(row => row.Offer.Id == id, cancellationToken);
        return row is null ? Failure<CandidateOfferDetail>("not_found")
            : new Result<CandidateOfferDetail>.Success(ToCandidate(row, clock.SubmissionTime()));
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
        var numbers = revisions.Items.Select(row => row.Revision).ToArray();
        var history = numbers.Length == 0 ? [] : await Approvals(offer).Where(row => numbers.Contains(row.Revision))
            .OrderBy(row => row.Version).ToArrayAsync(cancellationToken);
        var byRevision = history.ToLookup(row => row.Revision);
        var deliveries = numbers.Length == 0 ? new Dictionary<int, DateTimeOffset?>() : await database.Set<StoredOfferDelivery>().AsNoTracking()
            .Where(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id && numbers.Contains(row.Revision))
            .ToDictionaryAsync(row => row.Revision, row => (DateTimeOffset?)row.SentAt, cancellationToken);
        return new Result<PagedResult<OfferRevisionDetail>>.Success(new(revisions.Items.Select(row => new OfferRevisionDetail(
            row.Revision, row.CompensationMinor, row.Currency, row.Conditions, row.StartDate, row.ExpiresAt, row.CreatedAt, row.AuthorMembershipId,
            TemplateReference(row), byRevision[row.Revision].Select(ToApproval).ToArray(), deliveries.GetValueOrDefault(row.Revision))).ToArray(),
            revisions.Page, revisions.PageSize, revisions.Total));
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
        try
        {
            var sent = await database.Set<Offer>().SingleOrDefaultAsync(row =>
                row.OrganizationId == organization && row.ApplicationId == application.Id && row.Status == OfferStatus.Sent, cancellationToken);
            if (sent is not null)
            {
                var sentRevision = await Revisions(sent).SingleAsync(row => row.Revision == sent.Revision, cancellationToken);
                if (sent.StatusAt(sentRevision.ExpiresAt, now) == OfferStatus.Expired)
                {
                    sent.Expire(sentRevision.ExpiresAt, now);
                    await audit.RecordAsync("offer_expired", true, cancellationToken, organizationId: organization);
                }
            }

            database.Add(offer);
            database.Add(revision);
            database.Add(new OfferDraftReceipt(organization, actor.UserId, key, offer.Id, fingerprint, now.AddHours(24)));
            await audit.RecordAsync("offer_draft_created", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: OfferConfiguration.CurrentOfferIndex })
        {
            return Failure<StaffOfferDetail>("offer_exists");
        }

        return new Result<StaffOfferDetail>.Success(DraftReceipt(application.Id, revision));
    }

    public Task<Result<StaffOfferDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOfferRequest request, CancellationToken cancellationToken) =>
        EditAsync(actor, id, request, reopenApproval: false, cancellationToken);

    public Task<Result<StaffOfferDetail>> ReviseAsync(SessionActor actor, Guid id, UpdateOfferRequest request, CancellationToken cancellationToken) =>
        EditAsync(actor, id, request, reopenApproval: true, cancellationToken);

    private async Task<Result<StaffOfferDetail>> EditAsync(SessionActor actor, Guid id, UpdateOfferRequest request, bool reopenApproval,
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

        if (!await VisibleApplications(actor).ActiveApplications().AnyAsync(row => row.Id == offer.ApplicationId, cancellationToken))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        var current = await Revisions(offer).SingleAsync(row => row.Revision == offer.Revision, cancellationToken);
        var expiresAt = NormalizeTime(request.ExpiresAt);
        var now = clock.SubmissionTime();
        if (reopenApproval ? !offer.CanRevise(current.ExpiresAt, now) : offer.Status != OfferStatus.Draft)
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        if (!ValidDates(request.StartDate, expiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_input");
        }

        var terms = request.Terms ?? new OfferTermsRequest(current.CompensationMinor, current.Currency, current.Conditions);
        if (reopenApproval)
        {
            offer.Revise(current.ExpiresAt, now);
        }
        else
        {
            offer.ReviseDraft(now);
        }
        var revision = NewRevision(offer, request.StartDate, expiresAt, terms, actor.MembershipId!.Value, TemplateReference(current));
        database.Add(revision);
        try
        {
            await audit.RecordAsync(reopenApproval ? "offer_revised" : "offer_draft_revised", true, cancellationToken,
                actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        return new Result<StaffOfferDetail>.Success(ToDetail(offer, revision, actor, true, now));
    }

    public async Task<Result<StaffOfferDetail>> WithdrawAsync(SessionActor actor, Guid id, WithdrawOfferRequest request,
        CancellationToken cancellationToken)
    {
        if (!CanManage(actor))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        var reason = request.Reason.Trim();
        if (reason.Length == 0 || reason.Contains('\0'))
        {
            return Failure<StaffOfferDetail>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organization, cancellationToken))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        var row = await CurrentRevisions(actor, Visible(actor).Where(offer => offer.Id == id)).AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return Failure<StaffOfferDetail>("not_found");
        }

        if (row.Offer.Version != request.Version)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        var now = clock.SubmissionTime();
        if (!row.Offer.CanWithdraw(row.Revision.ExpiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        row.Offer.Withdraw(reason, row.Revision.ExpiresAt, now);
        try
        {
            await audit.RecordAsync("offer_withdrawn", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        return new Result<StaffOfferDetail>.Success(ToDetail(row.Offer, row.Revision, actor, row.IsActiveApplication, now, row.Approval, sentAt: row.SentAt));
    }

    public Task<Result<StaffOfferDetail>> SubmitAsync(SessionActor actor, Guid id, OfferApprovalRequest request, CancellationToken cancellationToken) =>
        ApplyApprovalAsync(actor, id, request.Version, OfferApprovalAction.Submitted, null, cancellationToken);

    public Task<Result<StaffOfferDetail>> ApproveAsync(SessionActor actor, Guid id, OfferApprovalRequest request, CancellationToken cancellationToken) =>
        ApplyApprovalAsync(actor, id, request.Version, OfferApprovalAction.Approved, null, cancellationToken);

    public Task<Result<StaffOfferDetail>> RejectApprovalAsync(SessionActor actor, Guid id, RejectOfferApprovalRequest request,
        CancellationToken cancellationToken) => ApplyApprovalAsync(actor, id, request.Version, OfferApprovalAction.Rejected,
        request.Reason.Trim(), cancellationToken);

    private async Task<Result<StaffOfferDetail>> ApplyApprovalAsync(SessionActor actor, Guid id, int version, OfferApprovalAction action,
        string? reason, CancellationToken cancellationToken)
    {
        var isSubmission = action == OfferApprovalAction.Submitted;
        if (isSubmission ? !CanManage(actor) : !CanApprove(actor))
        {
            return Failure<StaffOfferDetail>("forbidden");
        }

        if (action == OfferApprovalAction.Rejected && (string.IsNullOrWhiteSpace(reason) || reason.Contains('\0')))
        {
            return Failure<StaffOfferDetail>("invalid_input");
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

        if (offer.Version != version)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        if (!offer.CanApplyApproval(action) || !await VisibleApplications(actor).ActiveApplications()
            .AnyAsync(row => row.Id == offer.ApplicationId, cancellationToken)
            || isSubmission && await Approvals(offer).AnyAsync(row => row.Version == offer.Version && row.Action == OfferApprovalAction.Rejected,
                cancellationToken))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        var revision = await Revisions(offer).SingleAsync(row => row.Revision == offer.Revision, cancellationToken);
        if (!isSubmission)
        {
            var submission = await Approvals(offer).SingleAsync(row => row.Version == offer.Version && row.Action == OfferApprovalAction.Submitted,
                cancellationToken);
            if (await ActorMemberships(actor).AnyAsync(row => row.Id == revision.AuthorMembershipId || row.Id == submission.AuthorMembershipId,
                cancellationToken))
            {
                return Failure<StaffOfferDetail>("forbidden");
            }
        }

        var now = clock.SubmissionTime();
        if (action != OfferApprovalAction.Rejected && !ValidDates(revision.StartDate, revision.ExpiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        offer.ApplyApproval(action, now);
        var entry = new StoredOfferApproval(organization, id, offer.Version, offer.Revision, action, actor.MembershipId!.Value, now, reason);
        database.Add(entry);
        var code = action switch
        {
            OfferApprovalAction.Submitted => "offer_submitted",
            OfferApprovalAction.Approved => "offer_approved",
            _ => "offer_approval_rejected"
        };
        try
        {
            await audit.RecordAsync(code, true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        return new Result<StaffOfferDetail>.Success(ToDetail(offer, revision, actor, true, now, entry));
    }

    public async Task<Result<StaffOfferDetail>> SendAsync(SessionActor actor, Guid id, OfferApprovalRequest request,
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

        if (offer.Status != OfferStatus.Approved)
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        var recipient = await (from application in VisibleApplications(actor).ActiveApplications()
                               join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                                   on new { application.OrganizationId, application.CandidateId }
                                   equals new { candidate.OrganizationId, CandidateId = candidate.Id }
                               where application.Id == offer.ApplicationId
                               select candidate.UserId).SingleOrDefaultAsync(cancellationToken);
        var revision = await Revisions(offer).SingleAsync(row => row.Revision == offer.Revision, cancellationToken);
        var approval = await Approvals(offer).SingleOrDefaultAsync(row => row.Version == offer.Version
            && row.Revision == offer.Revision && row.Action == OfferApprovalAction.Approved, cancellationToken);
        var now = clock.SubmissionTime();
        if (recipient is null || approval is null || !ValidDates(revision.StartDate, revision.ExpiresAt, now))
        {
            return Failure<StaffOfferDetail>("invalid_transition");
        }

        offer.Send(now);
        database.Add(new StoredOfferDelivery(organization, id, offer.Revision, offer.Version, recipient.Value, actor.MembershipId!.Value, now));
        try
        {
            await audit.RecordAsync("offer_sent", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffOfferDetail>("version_conflict");
        }

        return new Result<StaffOfferDetail>.Success(ToDetail(offer, revision, actor, true, now, approval, sentAt: now));
    }

    public async Task<Result<OfferResponseReceipt>> RespondAsync(SessionActor actor, Guid id, OfferResponseRequest request, Guid key,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure<OfferResponseReceipt>("forbidden");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (key == Guid.Empty || request.Decision is not (OfferDecision.Accept or OfferDecision.Decline)
            || request.Decision == OfferDecision.Decline && reason is null || reason?.Contains('\0') == true)
        {
            return Failure<OfferResponseReceipt>("invalid_input");
        }

        var visible = CandidateOffers(actor).Where(row => row.Offer.Id == id);
        var organization = await visible.Select(row => (Guid?)row.Offer.OrganizationId).SingleOrDefaultAsync(cancellationToken);
        if (organization is not Guid organizationId)
        {
            return Failure<OfferResponseReceipt>("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return Failure<OfferResponseReceipt>("not_found");
        }

        var row = await visible.AsTracking().SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return Failure<OfferResponseReceipt>("not_found");
        }

        var now = clock.SubmissionTime();
        var requests = database.Set<StoredOfferResponseRequest>().Where(entry => entry.OrganizationId == organizationId);
        await requests.Where(entry => entry.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request with { Reason = reason })));
        var prior = await requests.AsNoTracking().SingleOrDefaultAsync(entry => entry.UserId == actor.UserId && entry.Key == key, cancellationToken);
        if (prior is not null)
        {
            if (prior.OfferId != id || prior.RequestHash != fingerprint)
            {
                return Failure<OfferResponseReceipt>("idempotency_conflict");
            }

            var original = await database.Set<StoredOfferResponse>().AsNoTracking().SingleAsync(entry =>
                entry.OrganizationId == organizationId && entry.OfferId == id, cancellationToken);
            var onboardingId = await database.Set<Onboarding>().AsNoTracking().Where(entry =>
                entry.OrganizationId == organizationId && entry.OfferId == id).Select(entry => (Guid?)entry.Id).SingleOrDefaultAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Receipt(original, onboardingId);
        }

        if (row.Offer.Version != request.Version)
        {
            return Failure<OfferResponseReceipt>("version_conflict");
        }

        now = clock.SubmissionTime();
        if (!row.IsActiveApplication || row.Revision.Revision != row.Offer.Revision || row.Offer.StatusAt(row.Revision.ExpiresAt, now) != OfferStatus.Sent)
        {
            return Failure<OfferResponseReceipt>("invalid_transition");
        }

        var decision = request.Decision.Value;
        row.Offer.Respond(decision, row.Revision.ExpiresAt, now);
        var response = new StoredOfferResponse(organizationId, id, row.Offer.Revision, row.Offer.Version, decision, now, reason);
        database.Add(response);
        database.Add(new StoredOfferResponseRequest(organizationId, actor.UserId, key, id, fingerprint, now.AddHours(24)));
        Onboarding? onboarding = null;
        if (decision == OfferDecision.Accept)
        {
            onboarding = new Onboarding(Guid.NewGuid(), organizationId, id, row.Offer.ApplicationId, row.Revision.StartDate, now);
            database.Add(onboarding);
            audit.AddEvent("onboarding_planned", true, actor.UserId, actor.SessionId, organizationId);
        }

        try
        {
            await audit.RecordAsync(decision == OfferDecision.Accept ? "offer_accepted" : "offer_declined", true, cancellationToken,
                actor.UserId, actor.SessionId, organizationId);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<OfferResponseReceipt>("version_conflict");
        }

        return Receipt(response, onboarding?.Id);
    }

    private IQueryable<CurrentOffer> CurrentRevisions(SessionActor actor, IQueryable<Offer> offers)
    {
        var activeApplications = VisibleApplications(actor).ActiveApplications();
        var approvals = database.Set<StoredOfferApproval>().AsNoTracking();
        var deliveries = database.Set<StoredOfferDelivery>().AsNoTracking();
        var responses = database.Set<StoredOfferResponse>().AsNoTracking();
        var ownMemberships = ActorMemberships(actor);
        return from offer in offers
               join revision in database.Set<OfferRevision>().AsNoTracking() on new { offer.OrganizationId, OfferId = offer.Id, offer.Revision }
                   equals new { revision.OrganizationId, revision.OfferId, revision.Revision }
               select new CurrentOffer
               {
                   Offer = offer,
                   Revision = revision,
                   IsActiveApplication = activeApplications.Any(row => row.Id == offer.ApplicationId),
                   Approval = approvals.Where(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id
                       && row.Revision == offer.Revision && row.Version <= offer.Version).OrderByDescending(row => row.Version).FirstOrDefault(),
                   SentAt = deliveries.Where(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id && row.Revision == offer.Revision)
                       .Select(row => (DateTimeOffset?)row.SentAt).FirstOrDefault(),
                   Response = responses.FirstOrDefault(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id
                       && row.Revision == offer.Revision && row.Version <= offer.Version),
                   OwnApproval = offer.Status == OfferStatus.PendingApproval && ownMemberships.Any(member =>
                       member.Id == revision.AuthorMembershipId || approvals.Any(row => row.OrganizationId == offer.OrganizationId
                           && row.OfferId == offer.Id && row.Version == offer.Version && row.AuthorMembershipId == member.Id))
               };
    }

    private IQueryable<CurrentOffer> CandidateOffers(SessionActor actor)
    {
        var owned = from application in database.Set<CandidateApplication>().AsNoTracking()
                    join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                        on new { application.OrganizationId, application.CandidateId }
                        equals new { candidate.OrganizationId, CandidateId = candidate.Id }
                    where candidate.UserId == actor.UserId
                    select application;
        var active = owned.ActiveApplications();
        var deliveries = database.Set<StoredOfferDelivery>().AsNoTracking().Where(row => row.RecipientUserId == actor.UserId);
        return from offer in database.Set<Offer>().AsNoTracking()
               join delivery in deliveries on new { offer.OrganizationId, OfferId = offer.Id } equals new { delivery.OrganizationId, delivery.OfferId }
               join revision in database.Set<OfferRevision>().AsNoTracking()
                   on new { delivery.OrganizationId, delivery.OfferId, delivery.Revision }
                   equals new { revision.OrganizationId, revision.OfferId, revision.Revision }
               where (delivery.Revision < offer.Revision || offer.Status == OfferStatus.Sent || offer.Status == OfferStatus.Expired || offer.Status == OfferStatus.Declined
                    || offer.Status == OfferStatus.Accepted || offer.Status == OfferStatus.Withdrawn)
                   && owned.Any(row => row.Id == offer.ApplicationId && row.OrganizationId == offer.OrganizationId)
                   && !deliveries.Any(newer => newer.OrganizationId == delivery.OrganizationId && newer.OfferId == delivery.OfferId
                       && newer.Revision > delivery.Revision)
               select new CurrentOffer
               {
                   Offer = offer,
                   Revision = revision,
                   SentAt = delivery.SentAt,
                   SentVersion = delivery.Version,
                   IsActiveApplication = active.Any(row => row.Id == offer.ApplicationId && row.OrganizationId == offer.OrganizationId)
               };
    }

    private static IQueryable<CurrentOffer> FilterStatus(IQueryable<CurrentOffer> rows, OfferStatus? status, DateTimeOffset now) => status switch
    {
        null => rows,
        OfferStatus.Withdrawn => rows.Where(row => row.Offer.Status == OfferStatus.Withdrawn || row.Offer.Revision != row.Revision.Revision),
        OfferStatus.Expired => rows.Where(row => row.Offer.Revision == row.Revision.Revision && (row.Offer.Status == OfferStatus.Expired
            || row.Offer.Status == OfferStatus.Sent && row.Revision.ExpiresAt <= now)),
        OfferStatus.Sent => rows.Where(row => row.Offer.Revision == row.Revision.Revision && row.Offer.Status == OfferStatus.Sent
            && (row.Revision.ExpiresAt == null || row.Revision.ExpiresAt > now)),
        _ => rows.Where(row => row.Offer.Revision == row.Revision.Revision && row.Offer.Status == status)
    };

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

    private IQueryable<StoredOfferApproval> Approvals(Offer offer) => database.Set<StoredOfferApproval>().AsNoTracking()
        .Where(row => row.OrganizationId == offer.OrganizationId && row.OfferId == offer.Id && row.Version <= offer.Version);

    private IQueryable<Membership> ActorMemberships(SessionActor actor) =>
        database.Memberships.AsNoTracking().Where(row => row.OrganizationId == actor.OrganizationId && row.UserId == actor.UserId);

    private async Task<bool> LockContextAsync(SessionActor actor, Guid organization, CancellationToken cancellationToken) =>
        await database.LockOrganizationAsync(organization, cancellationToken) is not null
        && await database.VacancyMembershipStillActiveAsync(actor, cancellationToken);

    private static OfferRevision NewRevision(Offer offer, DateOnly startDate, DateTimeOffset? expiresAt, OfferTermsRequest terms, Guid author,
        OfferTemplateReference? template) => new(offer, new Money(terms.CompensationMinor, terms.Currency), terms.Conditions, startDate,
            expiresAt, author, template?.Id, template?.Version);

    private static StaffOfferDetail ToDetail(Offer offer, OfferRevision revision, SessionActor actor, bool activeApplication, DateTimeOffset now,
        StoredOfferApproval? approval = null, bool ownApproval = false, DateTimeOffset? sentAt = null, StoredOfferResponse? response = null) =>
        new(offer.Id, offer.ApplicationId, offer.Version, offer.Revision, offer.StatusAt(revision.ExpiresAt, now), revision.CompensationMinor, revision.Currency,
            revision.Conditions, revision.StartDate, revision.ExpiresAt, Actions(offer, revision, actor, activeApplication, now, approval, ownApproval),
            TemplateReference(revision), approval is null ? null : ToApproval(approval), sentAt,
            response is null ? null : new OfferResponseDetail(response.Decision, response.RespondedAt, response.Reason), offer.WithdrawalReason);

    private static CandidateOfferDetail ToCandidate(CurrentOffer row, DateTimeOffset now)
    {
        var current = row.Offer.Revision == row.Revision.Revision;
        var status = current ? row.Offer.StatusAt(row.Revision.ExpiresAt, now) : OfferStatus.Withdrawn;
        return new(row.Offer.Id, row.Offer.ApplicationId, current ? row.Offer.Version : row.SentVersion, row.Revision.Revision, status,
            row.Revision.CompensationMinor, row.Revision.Currency, row.Revision.Conditions, row.Revision.StartDate, row.Revision.ExpiresAt,
            row.SentAt!.Value, row.IsActiveApplication && status == OfferStatus.Sent ? ["respond"] : []);
    }

    private static Result<OfferResponseReceipt> Receipt(StoredOfferResponse row, Guid? onboardingId) =>
        new Result<OfferResponseReceipt>.Success(new(row.OfferId, row.Version, row.Revision,
            row.Decision == OfferDecision.Accept ? OfferStatus.Accepted : OfferStatus.Declined, row.RespondedAt, row.Reason, onboardingId));

    private static string[] Actions(Offer offer, OfferRevision revision, SessionActor actor, bool activeApplication, DateTimeOffset now,
        StoredOfferApproval? approval, bool ownApproval)
    {
        var validDates = ValidDates(revision.StartDate, revision.ExpiresAt, now);
        if (CanManage(actor))
        {
            if (!activeApplication)
            {
                return offer.CanWithdraw(revision.ExpiresAt, now) ? ["withdraw"] : [];
            }

            return offer.StatusAt(revision.ExpiresAt, now) switch
            {
                OfferStatus.Draft => validDates && approval?.Action != OfferApprovalAction.Rejected
                    ? ["editDraft", "submit", "withdraw"] : ["editDraft", "withdraw"],
                OfferStatus.PendingApproval => ["withdraw"],
                OfferStatus.Approved => validDates ? ["send", "revise", "withdraw"] : ["revise", "withdraw"],
                OfferStatus.Sent => ["revise", "withdraw"],
                _ => []
            };
        }

        return activeApplication && CanApprove(actor) && !ownApproval && offer.Status == OfferStatus.PendingApproval
            ? validDates ? ["approve", "rejectApproval"] : ["rejectApproval"]
            : [];
    }

    private static OfferApprovalDetail ToApproval(StoredOfferApproval approval) =>
        new(approval.Version, approval.Revision, approval.Action, approval.AuthorMembershipId, approval.OccurredAt, approval.Reason);

    private static StaffOfferDetail DraftReceipt(Guid applicationId, OfferRevision revision) =>
        new(revision.OfferId, applicationId, 1, 1, OfferStatus.Draft, revision.CompensationMinor, revision.Currency,
            revision.Conditions, revision.StartDate, revision.ExpiresAt, ["editDraft", "submit", "withdraw"], TemplateReference(revision));

    private static OfferTemplateReference? TemplateReference(OfferRevision revision) => revision.TemplateId is Guid id
        ? new OfferTemplateReference(id, revision.TemplateVersion!.Value) : null;

    private static DateTimeOffset? NormalizeTime(DateTimeOffset? value) => value is DateTimeOffset date
        ? new DateTimeOffset(date.UtcTicks - date.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero) : null;

    private static bool ValidDates(DateOnly start, DateTimeOffset? expires, DateTimeOffset now) =>
        start >= DateOnly.FromDateTime(now.UtcDateTime) && (expires is null || expires > now);

    private static bool CanManage(SessionActor actor) => actor.Role == UserRole.Hr && actor.CanReadVacancies();

    private static bool IsCandidate(SessionActor actor) => actor.Role == UserRole.Candidate && actor.OrganizationId is null && actor.MembershipId is null;

    private static bool CanApprove(SessionActor actor) => actor.Role == UserRole.HiringManager && actor.CanReadVacancies();

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);

    private sealed class CurrentOffer
    {
        public required Offer Offer { get; init; }
        public required OfferRevision Revision { get; init; }
        public bool IsActiveApplication { get; init; }
        public StoredOfferApproval? Approval { get; init; }
        public bool OwnApproval { get; init; }
        public DateTimeOffset? SentAt { get; init; }
        public int SentVersion { get; init; }
        public StoredOfferResponse? Response { get; init; }
    }
}
