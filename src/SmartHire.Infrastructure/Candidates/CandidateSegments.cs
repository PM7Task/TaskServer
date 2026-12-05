using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal sealed class CandidateSegments(SmartHireDbContext database, IRecruitingCandidates candidates, TimeProvider clock, AuthPersistence audit)
    : ICandidateSegments
{
    public async Task<Result<PagedResult<CandidateSegmentDetail>>> ListAsync(SessionActor actor, PageRequest page, string? search,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadCandidates())
        {
            return new Result<PagedResult<CandidateSegmentDetail>>.Failure("forbidden");
        }

        var rows = OwnedBy(actor).AsNoTracking();
        if (search is { Length: > 0 })
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var result = await DatabasePaging.ReadAsync(rows.OrderByDescending(row => row.UpdatedAt).ThenBy(row => row.Id), page, cancellationToken);
        return new Result<PagedResult<CandidateSegmentDetail>>.Success(new(result.Items.Select(ToDetail).ToArray(), result.Page, result.PageSize,
            result.Total));
    }

    public Task<Result<CandidateSegmentDetail>> CreateAsync(SessionActor actor, CreateCandidateSegmentRequest request,
        CancellationToken cancellationToken) => WriteAsync<CandidateSegmentDetail>(actor, "candidate_segment_created", async () =>
    {
        if (!await CheckVacancyAsync(actor, request.Filters.VacancyId, cancellationToken))
        {
            return new Result<CandidateSegmentDetail>.Failure("not_found");
        }

        var row = new CandidateSegment(Guid.NewGuid(), actor.OrganizationId!.Value, actor.MembershipId!.Value, request.Name,
            ToCriteria(request.Filters), clock.GetUtcNow());
        database.Add(row);
        return new Result<CandidateSegmentDetail>.Success(ToDetail(row));
    }, cancellationToken);

    public Task<Result<CandidateSegmentDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateCandidateSegmentRequest request,
        CancellationToken cancellationToken) => WriteAsync<CandidateSegmentDetail>(actor, "candidate_segment_updated", async () =>
    {
        var row = await OwnedBy(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return new Result<CandidateSegmentDetail>.Failure("not_found");
        }

        if (row.Version != request.Version)
        {
            return new Result<CandidateSegmentDetail>.Failure("version_conflict");
        }

        if (!await CheckVacancyAsync(actor, request.Filters.VacancyId, cancellationToken))
        {
            return new Result<CandidateSegmentDetail>.Failure("not_found");
        }

        row.Revise(request.Name, ToCriteria(request.Filters), clock.GetUtcNow());
        return new Result<CandidateSegmentDetail>.Success(ToDetail(row));
    }, cancellationToken);

    public Task<Result<bool>> DeleteAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "candidate_segment_deleted", async () =>
        {
            var row = await OwnedBy(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (row is null)
            {
                return new Result<bool>.Failure("not_found");
            }

            if (row.Version != version)
            {
                return new Result<bool>.Failure("version_conflict");
            }

            database.Remove(row);
            return new Result<bool>.Success(true);
        }, cancellationToken);

    public async Task<Result<PagedResult<RecruitingCandidateCard>>> ResultsAsync(SessionActor actor, Guid id, PageRequest page,
        CandidateSort sort, CancellationToken cancellationToken)
    {
        if (!actor.CanReadCandidates())
        {
            return new Result<PagedResult<RecruitingCandidateCard>>.Failure("forbidden");
        }

        var row = await OwnedBy(actor).AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (row is null)
        {
            return new Result<PagedResult<RecruitingCandidateCard>>.Failure("not_found");
        }

        return await candidates.ListAsync(actor,
            new RecruitingCandidateQuery(page, row.Search, row.VacancyId, row.Stage, ToOrigin(row.LinkedAccount), sort, row.Tag, row.InReserve),
            cancellationToken);
    }

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string eventCode, Func<Task<Result<T>>> write, CancellationToken cancellationToken)
    {
        if (!actor.CanReadCandidates())
        {
            return new Result<T>.Failure("forbidden");
        }

        var organizationId = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<T>.Failure("forbidden");
        }

        var result = await write();
        if (result is Result<T>.Success)
        {
            try
            {
                await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new Result<T>.Failure("version_conflict");
            }
        }

        return result;
    }

    private IQueryable<CandidateSegment> OwnedBy(SessionActor actor) => database.Set<CandidateSegment>()
        .Where(row => row.OrganizationId == actor.OrganizationId && row.MembershipId == actor.MembershipId);

    private Task<bool> CheckVacancyAsync(SessionActor actor, Guid? id, CancellationToken cancellationToken) => id is not Guid vacancyId
        ? Task.FromResult(true) : database.VacanciesVisibleTo(actor).AnyAsync(row => row.Id == vacancyId, cancellationToken);

    private static CandidateSegmentCriteria ToCriteria(CandidateSegmentFilters filters) => new(filters.Search, filters.VacancyId, filters.Stage,
        filters.Origin is CandidateOrigin origin ? origin == CandidateOrigin.SelfApplied : null, filters.Tag, filters.InReserve);

    private static CandidateOrigin? ToOrigin(bool? linked) => linked is bool account
        ? account ? CandidateOrigin.SelfApplied : CandidateOrigin.StaffIntake : null;

    private static CandidateSegmentDetail ToDetail(CandidateSegment row) => new(row.Id, row.Name,
        new CandidateSegmentFilters(row.Search, row.VacancyId, row.Stage, ToOrigin(row.LinkedAccount), row.Tag, row.InReserve), row.Version, row.UpdatedAt);
}
