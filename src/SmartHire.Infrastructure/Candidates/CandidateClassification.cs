using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal sealed class CandidateClassification(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : ICandidateClassification
{
    public Task<Result<RecruitingCandidateTag>> AddTagAsync(SessionActor actor, Guid id, AddRecruitingCandidateTagRequest request,
        CancellationToken cancellationToken) => ChangeAsync(actor, id, async organizationId =>
    {
        var name = request.Name.Trim();
        var normalized = name.ToUpperInvariant();
        var existing = await Tags(organizationId, id).SingleOrDefaultAsync(row => row.NormalizedName == normalized, cancellationToken);
        if (existing is not null)
        {
            return new RecruitingCandidateTag(existing.Id, existing.Name);
        }

        var tag = new CandidateTag(Guid.NewGuid(), organizationId, id, name, normalized);
        database.Add(tag);
        Audit(actor, organizationId, "candidate_tag_added");
        return new RecruitingCandidateTag(tag.Id, tag.Name);
    }, cancellationToken);

    public Task<Result<bool>> RemoveTagAsync(SessionActor actor, Guid id, Guid tagId, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async organizationId =>
        {
            var tag = await Tags(organizationId, id).SingleOrDefaultAsync(row => row.Id == tagId, cancellationToken);
            if (tag is not null)
            {
                database.Remove(tag);
                Audit(actor, organizationId, "candidate_tag_removed");
            }

            return tag is not null;
        }, cancellationToken);

    public Task<Result<bool>> SetReserveAsync(SessionActor actor, Guid id, bool inReserve, CancellationToken cancellationToken) =>
        ChangeAsync(actor, id, async organizationId =>
        {
            var active = await database.Set<CandidateReserveEntry>().SingleOrDefaultAsync(row => row.OrganizationId == organizationId
                && row.CandidateId == id && row.ExitedAt == null, cancellationToken);
            if (inReserve == (active is not null))
            {
                return false;
            }

            if (active is null)
            {
                database.Add(new CandidateReserveEntry(Guid.NewGuid(), organizationId, id, clock.GetUtcNow()));
            }
            else
            {
                active.Exit(clock.GetUtcNow());
            }

            Audit(actor, organizationId, inReserve ? "candidate_reserve_entered" : "candidate_reserve_exited");
            return true;
        }, cancellationToken);

    private async Task<Result<T>> ChangeAsync<T>(SessionActor actor, Guid id, Func<Guid, Task<T>> change, CancellationToken cancellationToken)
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

        var vacancies = database.VacanciesVisibleTo(actor);
        if (!await database.CandidatesInScope(actor, vacancies, database.ApplicationsForVacancies(vacancies))
            .AnyAsync(row => row.Id == id, cancellationToken))
        {
            return new Result<T>.Failure("not_found");
        }

        var result = await change(organizationId);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<T>.Success(result);
    }

    private IQueryable<CandidateTag> Tags(Guid organizationId, Guid candidateId) => database.Set<CandidateTag>()
        .Where(row => row.OrganizationId == organizationId && row.CandidateId == candidateId);

    private void Audit(SessionActor actor, Guid organizationId, string code) =>
        audit.AddEvent(code, true, actor.UserId, actor.SessionId, organizationId);
}
