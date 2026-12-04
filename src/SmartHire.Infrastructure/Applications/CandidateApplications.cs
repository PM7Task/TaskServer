using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class CandidateApplications(SmartHireDbContext database, TimeProvider clock) : ICandidateApplications
{
    public async Task<Result<CandidateApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure("forbidden");
        }

        if (key == Guid.Empty || request.VacancyId == Guid.Empty)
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

        var now = clock.GetUtcNow();
        now = new DateTimeOffset(now.UtcTicks - now.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
        var submissions = database.Set<StoredApplicationSubmission>().Where(row => row.OrganizationId == organization);
        await submissions.Where(row => row.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        var replay = await submissions.AsNoTracking().Include(row => row.Application).SingleOrDefaultAsync(
            row => row.CandidateId == actor.UserId && row.Key == key, cancellationToken);
        if (replay?.Application is { } original && original.VacancyId == request.VacancyId)
        {
            if (original.PublicationId != request.PublicationId)
            {
                return Failure("idempotency_conflict");
            }

            await transaction.CommitAsync(cancellationToken);
            return new Result<CandidateApplicationDetail>.Success(SubmittedResult(original));
        }

        var vacancy = await vacancies.SingleOrDefaultAsync(row => row.Id == request.VacancyId && row.OrganizationId == organization
            && row.Status == VacancyStatus.Published && row.ApprovedAt.HasValue && row.PublishedAt.HasValue, cancellationToken);
        if (vacancy is null)
        {
            return Failure("not_found");
        }

        if (replay is not null)
        {
            return Failure("idempotency_conflict");
        }

        if (request.PublicationId is Guid publicationId && !await database.Set<VacancyPublication>().AnyAsync(row => row.Id == publicationId
            && row.OrganizationId == organization && row.VacancyId == vacancy.Id && row.EndedAt == null, cancellationToken))
        {
            return Failure("invalid_publication");
        }

        if (await OwnedBy(actor).AnyAsync(row => row.VacancyId == vacancy.Id
            && row.CanonicalStage != ApplicationStage.Withdrawn && row.CanonicalStage != ApplicationStage.Hired
            && row.CanonicalStage != ApplicationStage.Rejected, cancellationToken))
        {
            return Failure("application_exists");
        }

        var created = new CandidateApplication(Guid.NewGuid(), vacancy.Id, organization, actor.UserId, vacancy.Title, request.PublicationId, now);
        database.Add(created);
        database.Add(new StoredApplicationSubmission(organization, actor.UserId, key, created.Id, now.AddHours(24)));
        AddEvent(created);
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

    public async Task<Result<PagedResult<CandidateApplicationEvent>>> TimelineAsync(SessionActor actor, Guid id, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return new Result<PagedResult<CandidateApplicationEvent>>.Failure("forbidden");
        }

        if (!await OwnedBy(actor).AnyAsync(row => row.Id == id, cancellationToken))
        {
            return new Result<PagedResult<CandidateApplicationEvent>>.Failure("not_found");
        }

        var rows = database.Set<StoredApplicationEvent>().AsNoTracking().Where(row => row.ApplicationId == id).OrderBy(row => row.Version)
            .Select(row => new CandidateApplicationEvent(row.Version, row.StageId, row.CanonicalStage, row.StatusReason, row.OccurredAt));
        return new Result<PagedResult<CandidateApplicationEvent>>.Success(await DatabasePaging.ReadAsync(rows, page, cancellationToken));
    }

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
        AddEvent(application);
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
        .Where(row => row.CandidateId == actor.UserId);

    private void AddEvent(CandidateApplication row) => database.Add(new StoredApplicationEvent(row.Id, row.Version, row.StageId,
        row.CanonicalStage, row.StatusReason, row.UpdatedAt));

    private static bool IsCandidate(SessionActor actor) => actor.Role == UserRole.Candidate && actor.OrganizationId is null && actor.MembershipId is null;

    private static Result<CandidateApplicationDetail> Failure(string code) => new Result<CandidateApplicationDetail>.Failure(code);

    private static CandidateApplicationDetail ToDetail(CandidateApplication row) => new(row.Id, row.VacancyId, row.VacancyTitle, row.StageId,
        row.CanonicalStage, row.StatusReason, row.Version, row.CreatedAt, row.UpdatedAt, row.CanWithdraw ? ["withdraw"] : []);

    private static CandidateApplicationDetail SubmittedResult(CandidateApplication row) => new(row.Id, row.VacancyId, row.VacancyTitle,
        CandidateApplication.InitialStageId, ApplicationStage.New, null, 1, row.CreatedAt, row.CreatedAt, ["withdraw"]);
}
