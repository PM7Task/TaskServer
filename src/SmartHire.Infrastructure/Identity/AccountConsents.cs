using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AccountConsents(SmartHireDbContext database, AuthPersistence audit, ConsentPolicy policy, TimeProvider clock) : IAccountConsents
{
    public Task<PagedResult<ConsentSummary>> ListAsync(Guid userId, PageRequest page, CancellationToken cancellationToken) =>
        DatabasePaging.ReadAsync(database.AccountConsents.Where(row => row.UserId == userId)
            .OrderByDescending(row => row.GrantedAt).ThenBy(row => row.Id)
            .Select(row => new ConsentSummary(row.Id, row.Purpose, row.PolicyVersion, row.GrantedAt, row.RevokedAt)), page, cancellationToken);

    public async Task<Result<ConsentGrant>> GrantAsync(SessionActor actor, GrantConsentRequest request, CancellationToken cancellationToken)
    {
        if (!policy.IsCurrent(request.Purpose, request.PolicyVersion))
        {
            return new Result<ConsentGrant>.Failure("consent_policy_unavailable");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await audit.LockUserAsync(actor.UserId, cancellationToken) is null)
        {
            return new Result<ConsentGrant>.Failure("unauthenticated");
        }

        var active = await database.AccountConsents.SingleOrDefaultAsync(row => row.UserId == actor.UserId
            && row.Purpose == request.Purpose && row.RevokedAt == null, cancellationToken);
        if (active is not null && string.Equals(active.PolicyVersion, request.PolicyVersion, StringComparison.Ordinal))
        {
            return new Result<ConsentGrant>.Success(new ConsentGrant(Summary(active), false));
        }

        var now = clock.GetUtcNow();
        if (active is not null)
        {
            active.Revoke(now);
            await database.SaveChangesAsync(cancellationToken);
        }

        var grant = new AccountConsent(Guid.NewGuid(), actor.UserId, request.Purpose, request.PolicyVersion, now);
        database.AccountConsents.Add(grant);
        await audit.RecordAsync("consent_granted", true, cancellationToken, actor.UserId, actor.SessionId);
        await transaction.CommitAsync(cancellationToken);
        return new Result<ConsentGrant>.Success(new ConsentGrant(Summary(grant), true));
    }

    public async Task<bool> RevokeAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await audit.LockUserAsync(actor.UserId, cancellationToken) is null)
        {
            return false;
        }

        var grant = await database.AccountConsents.SingleOrDefaultAsync(row => row.Id == id && row.UserId == actor.UserId, cancellationToken);
        if (grant is null)
        {
            return false;
        }

        if (grant.RevokedAt is null)
        {
            grant.Revoke(clock.GetUtcNow());
            await audit.RecordAsync("consent_revoked", true, cancellationToken, actor.UserId, actor.SessionId);
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    private static ConsentSummary Summary(AccountConsent row) =>
        new(row.Id, row.Purpose, row.PolicyVersion, row.GrantedAt, row.RevokedAt);
}
