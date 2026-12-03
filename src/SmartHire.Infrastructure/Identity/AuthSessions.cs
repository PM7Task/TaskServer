using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AuthSessions(
    SmartHireDbContext database,
    UserManager<SmartHireUser> users,
    IAccessTokenIssuer accessTokens,
    TimeProvider clock) : IAuthSessions
{
    private static readonly TimeSpan AccessLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);
    private static readonly SmartHireUser DummyAccount = new();
    private static readonly string DummyHash = new PasswordHasher<SmartHireUser>().HashPassword(
        DummyAccount, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

    public async Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var user = new SmartHireUser
        {
            Id = Guid.NewGuid(),
            Email = request.Email.Trim(),
            UserName = request.Email.Trim(),
            DisplayName = request.DisplayName.Trim(),
            IsCandidate = true,
            CreatedAt = now,
            LockoutEnabled = true
        };
        try
        {
            var result = await users.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                return Failure("registration_failed");
            }

            var response = CreateSession(user, CandidateContext(), now);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Result<AuthResponse>.Success(response);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return Failure("registration_failed");
        }
    }

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || await users.IsLockedOutAsync(user))
        {
            users.PasswordHasher.VerifyHashedPassword(DummyAccount, DummyHash, request.Password);
            return Failure("invalid_credentials");
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            return Failure("invalid_credentials");
        }

        var reset = await users.ResetAccessFailedCountAsync(user);
        if (!reset.Succeeded)
        {
            return Failure("invalid_credentials");
        }

        var context = await ResolveContextAsync(user, request.MembershipId, useDefaultMembership: true, cancellationToken);
        if (context is null)
        {
            return Failure("context_required");
        }

        var response = CreateSession(user, context, clock.GetUtcNow());
        await database.SaveChangesAsync(cancellationToken);
        return new Result<AuthResponse>.Success(response);
    }

    public async Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        var hash = Hash(request.RefreshToken);
        var sessionId = await database.RefreshTokens.Where(token => token.Hash == hash)
            .Select(token => (Guid?)token.SessionId).SingleOrDefaultAsync(cancellationToken);
        if (sessionId is null)
        {
            return Failure("invalid_refresh_token");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var session = await LockSessionAsync(sessionId.Value, cancellationToken);
        var now = clock.GetUtcNow();
        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            return Failure("invalid_refresh_token");
        }

        var token = await database.RefreshTokens.SingleAsync(token => token.Hash == hash, cancellationToken);
        if (token.ConsumedAt is not null)
        {
            session.RevokedAt = now;
            database.SecurityEvents.Add(new StoredSecurityEvent
            {
                Id = Guid.NewGuid(),
                UserId = session.UserId,
                SessionId = session.Id,
                Code = "refresh_reuse",
                OccurredAt = now
            });
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Failure("refresh_reuse");
        }

        var user = await users.FindByIdAsync(session.UserId.ToString());
        var context = user is null ? null
            : await ResolveContextAsync(user, session.MembershipId, useDefaultMembership: false, cancellationToken);
        if (context is null || user is null)
        {
            session.RevokedAt = now;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Failure("invalid_refresh_token");
        }

        token.ConsumedAt = now;
        await database.SaveChangesAsync(cancellationToken);
        var response = Rotate(session, user, context, now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<AuthResponse>.Success(response);
    }

    public async Task<Result<AuthResponse>> SwitchAsync(Guid sessionId, Guid userId, Guid? currentMembershipId, Guid? membershipId,
        CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var session = await LockSessionAsync(sessionId, cancellationToken);
        var now = clock.GetUtcNow();
        if (session is null || session.UserId != userId || session.MembershipId != currentMembershipId
            || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            return Failure("unauthenticated");
        }

        var user = await users.FindByIdAsync(userId.ToString());
        var context = user is null ? null : await ResolveContextAsync(user, membershipId, useDefaultMembership: false, cancellationToken);
        if (context is null || user is null)
        {
            return Failure("context_forbidden");
        }

        await database.RefreshTokens.Where(token => token.SessionId == session.Id && token.ConsumedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(token => token.ConsumedAt, now), cancellationToken);
        session.MembershipId = membershipId;
        var response = Rotate(session, user, context, now);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<AuthResponse>.Success(response);
    }

    public Task<bool> IsActiveAsync(Guid sessionId, Guid userId, Guid? membershipId, Guid? organizationId, UserRole role,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return database.RefreshSessions.AnyAsync(session => session.Id == sessionId && session.UserId == userId
            && session.ExpiresAt > now && session.RevokedAt == null && session.MembershipId == membershipId
            && (membershipId == null
                ? organizationId == null && role == UserRole.Candidate && database.Users.Any(user => user.Id == userId && user.IsCandidate)
                : database.Memberships.Any(membership => membership.Id == membershipId && membership.UserId == userId
                    && membership.OrganizationId == organizationId && membership.Role == role)),
            cancellationToken);
    }

    public async Task<bool> RevokeAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var count = await database.RefreshSessions
            .Where(session => session.Id == sessionId && session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
        return count != 0;
    }

    public async Task RevokeAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await database.RefreshSessions.Where(session => session.UserId == userId && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
    }

    public async Task<PagedResult<SessionSummary>> ListAsync(Guid sessionId, Guid userId, PageRequest page, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var active = database.RefreshSessions.Where(session => session.UserId == userId && session.ExpiresAt > now && session.RevokedAt == null);
        var total = await active.LongCountAsync(cancellationToken);
        var offset = (long)(page.Page - 1) * page.PageSize;
        if (offset >= total || offset > int.MaxValue)
        {
            return new PagedResult<SessionSummary>([], page.Page, page.PageSize, total);
        }

        var items = await active
            .OrderByDescending(session => session.CreatedAt).ThenBy(session => session.Id)
            .Skip((int)offset).Take(page.PageSize)
            .Select(session => new SessionSummary(session.Id, session.MembershipId, session.CreatedAt, session.ExpiresAt, session.Id == sessionId))
            .ToArrayAsync(cancellationToken);
        return new PagedResult<SessionSummary>(items, page.Page, page.PageSize, total);
    }

    private async Task<StoredSession?> LockSessionAsync(Guid id, CancellationToken cancellationToken)
    {
        var rows = await database.RefreshSessions.FromSql($"SELECT * FROM refresh_sessions WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    private AuthResponse CreateSession(SmartHireUser user, AuthContext context, DateTimeOffset now)
    {
        var session = new StoredSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            MembershipId = context.MembershipId,
            CreatedAt = now,
            ExpiresAt = now.Add(RefreshLifetime)
        };
        database.RefreshSessions.Add(session);
        return Rotate(session, user, context, now);
    }

    private AuthResponse Rotate(StoredSession session, SmartHireUser user, AuthContext context, DateTimeOffset now)
    {
        var refreshToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=')
            .Replace('+', '-').Replace('/', '_');
        database.RefreshTokens.Add(new StoredRefreshToken { Hash = Hash(refreshToken), SessionId = session.Id });
        var authUser = new AuthUser(user.Id, user.DisplayName);
        return new AuthResponse(accessTokens.Issue(session.Id, authUser, context, now, AccessLifetime), refreshToken,
            (int)AccessLifetime.TotalSeconds, authUser, context);
    }

    private async Task<AuthContext?> ResolveContextAsync(SmartHireUser user, Guid? membershipId, bool useDefaultMembership,
        CancellationToken cancellationToken)
    {
        if (membershipId is null && user.IsCandidate)
        {
            return CandidateContext();
        }

        if (membershipId is null && !useDefaultMembership)
        {
            return null;
        }

        var memberships = await database.Memberships.Where(membership => membership.UserId == user.Id
                && (membershipId == null || membership.Id == membershipId))
            .Take(2).ToListAsync(cancellationToken);
        if (memberships.Count != 1)
        {
            return null;
        }

        var selected = memberships[0];
        return new AuthContext(selected.OrganizationId, selected.Id, selected.Role, []);
    }

    private static AuthContext CandidateContext() => new(null, null, UserRole.Candidate, []);

    private static string Hash(string rawToken) => Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(rawToken)));

    private static Result<AuthResponse>.Failure Failure(string code) => new(code);
}
