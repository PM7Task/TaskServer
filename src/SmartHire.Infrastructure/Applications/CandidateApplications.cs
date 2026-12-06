using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class CandidateApplications(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : ICandidateApplications
{
    public async Task<Result<CandidateApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure("forbidden");
        }

        if (key == Guid.Empty || request.VacancyId == Guid.Empty || request.CandidateId.HasValue)
        {
            return Failure("invalid_input");
        }

        var vacancies = database.Set<Vacancy>().AsNoTracking();
        var organizationId = await vacancies.Where(row => row.Id == request.VacancyId).Select(row => (Guid?)row.OrganizationId)
            .SingleOrDefaultAsync(cancellationToken);
        if (organizationId is not Guid organization)
        {
            return Failure("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null)
        {
            return Failure("not_found");
        }

        var now = clock.SubmissionTime();
        var original = await database.FindSubmissionAsync(organization, actor.UserId, key, now, cancellationToken);
        if (original is not null && original.Application.VacancyId == request.VacancyId)
        {
            if (!original.MatchesSubmission(request, actor.UserId))
            {
                return Failure("idempotency_conflict");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Result<CandidateApplicationDetail>.Success(SubmittedResult(original.Application));
        }

        var vacancy = await vacancies.SingleOrDefaultAsync(row => row.Id == request.VacancyId && row.OrganizationId == organization
            && row.Status == VacancyStatus.Published && row.ApprovedAt.HasValue && row.PublishedAt.HasValue, cancellationToken);
        if (vacancy is null)
        {
            return Failure("not_found");
        }

        if (original is not null)
        {
            return Failure("idempotency_conflict");
        }

        if (!await database.IsValidPublicationAsync(vacancy, request.PublicationId, cancellationToken))
        {
            return Failure("invalid_publication");
        }

        if (await database.HasActiveApplicationAsync(organization, actor.UserId, vacancy.Id, cancellationToken))
        {
            return Failure("application_exists");
        }

        if (!await database.Set<RecruitingCandidate>().AnyAsync(row => row.OrganizationId == organization && row.UserId == actor.UserId,
            cancellationToken))
        {
            var name = await database.Users.Where(row => row.Id == actor.UserId).Select(row => row.DisplayName).SingleAsync(cancellationToken);
            database.Add(new RecruitingCandidate(organization, actor.UserId, actor.UserId, null, name, null, now));
        }

        var created = await database.AddSubmissionAsync(vacancy, actor.UserId, actor.UserId, request.PublicationId, key, now, cancellationToken);
        audit.AddEvent("application_submitted", true, actor.UserId, actor.SessionId, organization);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<CandidateApplicationDetail>.Success(SubmittedResult(created));
    }

    public async Task<Result<PagedResult<CandidateApplicationDetail>>> ListAsync(SessionActor actor, CandidateApplicationQuery query,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return new Result<PagedResult<CandidateApplicationDetail>>.Failure("forbidden");
        }

        var rows = OwnedBy(actor).AsNoTracking();
        if (query.Stage is ApplicationStage stage)
        {
            rows = rows.Where(row => row.CanonicalStage == stage);
        }

        if (query.Search is { Length: > 0 } search)
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            rows = rows.Where(row => EF.Functions.ILike(row.VacancyTitle, pattern, "\\"));
        }

        var ordered = query.OldestFirst ? rows.OrderBy(row => row.UpdatedAt) : rows.OrderByDescending(row => row.UpdatedAt);
        var result = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id), query.Page, cancellationToken);
        return new Result<PagedResult<CandidateApplicationDetail>>.Success(new(result.Items.Select(ToDetail).ToArray(), result.Page, result.PageSize,
            result.Total));
    }

    public async Task<Result<CandidateApplicationDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure("forbidden");
        }

        var result = await OwnedBy(actor).AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return result is null ? Failure("not_found") : new Result<CandidateApplicationDetail>.Success(ToDetail(result));
    }

    public Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken) => IsCandidate(actor)
            ? database.ReadApplicationTimelineAsync(OwnedBy(actor), id, page, cancellationToken)
            : Task.FromResult<Result<PagedResult<CandidateApplicationEvent>>>(new Result<PagedResult<CandidateApplicationEvent>>.Failure("forbidden"));

    public async Task<Result<CandidateApplicationDetail>> WithdrawAsync(SessionActor actor, Guid id, WithdrawApplicationRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure("forbidden");
        }

        var owned = OwnedBy(actor).Where(row => row.Id == id);
        var organizationId = await owned.Select(row => (Guid?)row.OrganizationId).SingleOrDefaultAsync(cancellationToken);
        if (organizationId is not Guid organization)
        {
            return Failure("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null)
        {
            return Failure("not_found");
        }

        var application = await owned.SingleAsync(cancellationToken);
        if (application.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        if (!application.CanWithdraw)
        {
            return Failure("invalid_transition");
        }

        application.Withdraw(clock.GetUtcNow());
        database.AddApplicationEvent(application, ApplicationOutboxEvent.Withdrawn);
        audit.AddEvent("application_withdrawn", true, actor.UserId, actor.SessionId, organization);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return new Result<CandidateApplicationDetail>.Success(ToDetail(application));
    }

    private IQueryable<CandidateApplication> OwnedBy(SessionActor actor) => database.Set<CandidateApplication>()
        .Where(row => row.CandidateId == actor.UserId && database.Set<RecruitingCandidate>().Any(candidate => candidate.Id == row.CandidateId
            && candidate.OrganizationId == row.OrganizationId && candidate.UserId == actor.UserId));

    private static bool IsCandidate(SessionActor actor) => actor.Role == UserRole.Candidate && actor.OrganizationId is null && actor.MembershipId is null;

    private static Result<CandidateApplicationDetail> Failure(string code) => new Result<CandidateApplicationDetail>.Failure(code);

    private static CandidateApplicationDetail ToDetail(CandidateApplication row) => new(row.Id, row.VacancyId, row.VacancyTitle, row.StageId,
        row.CanonicalStage, row.StatusReason, row.Version, row.CreatedAt, row.UpdatedAt, row.CanWithdraw ? ["withdraw"] : []);

    private static CandidateApplicationDetail SubmittedResult(CandidateApplication row) => new(row.Id, row.VacancyId, row.VacancyTitle,
        row.SubmissionStageId, ApplicationStage.New, null, 1, row.CreatedAt, row.CreatedAt, ["withdraw"]);
}
