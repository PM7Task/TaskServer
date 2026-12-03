using System.Security.Cryptography;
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
    AuthPersistence persistence,
    OrganizationProvisioning provisioners,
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
                await persistence.RecordAsync("registration_failed", false, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return Failure("registration_failed");
            }

            var response = CreateSession(user, CandidateContext(), now, "candidate_registered");
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Result<AuthResponse>.Success(response);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            await persistence.RecordAsync("registration_failed", false, cancellationToken);
            return Failure("registration_failed");
        }
    }

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        var normalizedEmail = users.NormalizeEmail(request.Email.Trim());
        var userId = await database.Users.Where(user => user.NormalizedEmail == normalizedEmail)
            .Select(user => (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken);
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = userId is Guid id ? await persistence.LockUserAsync(id, cancellationToken) : null;
        if (user is null || await users.IsLockedOutAsync(user))
        {
            users.PasswordHasher.VerifyHashedPassword(DummyAccount, DummyHash, request.Password);
            await persistence.RecordAsync(user is null ? "login_failed" : "login_locked", false, cancellationToken, userId);
            await transaction.CommitAsync(cancellationToken);
            return Failure("invalid_credentials");
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user);
            await persistence.RecordAsync(await users.IsLockedOutAsync(user) ? "login_locked" : "login_failed", false,
                cancellationToken, user.Id);
            await transaction.CommitAsync(cancellationToken);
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
            await persistence.RecordAsync("login_context_denied", false, cancellationToken, user.Id);
            await transaction.CommitAsync(cancellationToken);
            return Failure("context_required");
        }

        var response = CreateSession(user, context, clock.GetUtcNow(), "login_succeeded");
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<AuthResponse>.Success(response);
    }

    public async Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return Failure("service_unavailable");
        }

        var hash = AuthPersistence.Hash(request.RefreshToken);
        var sessionId = await database.RefreshTokens.Where(token => token.Hash == hash)
            .Select(token => (Guid?)token.SessionId).SingleOrDefaultAsync(cancellationToken);
        if (sessionId is null)
        {
            await persistence.RecordAsync("refresh_denied", false, cancellationToken);
            return Failure("invalid_refresh_token");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var session = await LockSessionAsync(sessionId.Value, cancellationToken);
        var now = clock.GetUtcNow();
        if (session is null || session.RevokedAt is not null || session.ExpiresAt <= now)
        {
            await persistence.RecordAsync("refresh_denied", false, cancellationToken, session?.UserId, sessionId);
            await transaction.CommitAsync(cancellationToken);
            return Failure("invalid_refresh_token");
        }

        var token = await database.RefreshTokens.SingleAsync(token => token.Hash == hash, cancellationToken);
        if (token.ConsumedAt is not null)
        {
            session.RevokedAt = now;
            persistence.AddEvent("refresh_reuse", false, session.UserId, session.Id,
                await OrganizationForAsync(session.MembershipId, cancellationToken));
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Failure("refresh_reuse");
        }

        var user = await users.FindByIdAsync(session.UserId.ToString());
        var context = user is null ? null
            : await ResolveContextAsync(user, session.MembershipId, useDefaultMembership: false, cancellationToken);
        if (context is null || user is null || context.MembershipVersion != session.MembershipVersion)
        {
            session.RevokedAt = now;
            persistence.AddEvent("refresh_denied", false, session.UserId, session.Id);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Failure("invalid_refresh_token");
        }

        token.ConsumedAt = now;
        await database.SaveChangesAsync(cancellationToken);
        var response = Rotate(session, user, context, now);
        persistence.AddEvent("refresh_rotated", true, user.Id, session.Id, context.OrganizationId);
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
            await persistence.RecordAsync("context_switch_denied", false, cancellationToken, userId, sessionId,
                await OrganizationForAsync(currentMembershipId, cancellationToken));
            await transaction.CommitAsync(cancellationToken);
            return Failure("context_forbidden");
        }

        await database.RefreshTokens.Where(token => token.SessionId == session.Id && token.ConsumedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(token => token.ConsumedAt, now), cancellationToken);
        session.MembershipId = membershipId;
        session.MembershipVersion = context.MembershipVersion;
        var response = Rotate(session, user, context, now);
        persistence.AddEvent("context_switched", true, userId, sessionId, context.OrganizationId);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<AuthResponse>.Success(response);
    }

    public Task<bool> IsActiveAsync(SessionActor actor, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return database.RefreshSessions.AnyAsync(session => session.Id == actor.SessionId && session.UserId == actor.UserId
            && session.ExpiresAt > now && session.RevokedAt == null && session.MembershipId == actor.MembershipId
            && (actor.MembershipId == null
                ? actor.OrganizationId == null && actor.Role == UserRole.Candidate && database.Users.Any(user => user.Id == actor.UserId && user.IsCandidate)
                : database.Memberships.Any(membership => membership.Id == actor.MembershipId && membership.UserId == actor.UserId
                    && membership.OrganizationId == actor.OrganizationId && membership.Role == actor.Role && membership.IsActive
                    && membership.DepartmentId == actor.DepartmentId && membership.Version == session.MembershipVersion)),
            cancellationToken);
    }

    public async Task<bool> RevokeAsync(Guid sessionId, SessionActor actor, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var count = await database.RefreshSessions
            .Where(session => session.Id == sessionId && session.UserId == actor.UserId && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
        await persistence.RecordAsync(sessionId == actor.SessionId ? "logout" : "session_revoked", count != 0,
            cancellationToken, actor.UserId, sessionId, actor.OrganizationId);
        await transaction.CommitAsync(cancellationToken);
        return count != 0;
    }

    public async Task RevokeAllAsync(SessionActor actor, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        await database.RefreshSessions.Where(session => session.UserId == actor.UserId && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
        await persistence.RecordAsync("logout_all", true, cancellationToken, actor.UserId, actor.SessionId, actor.OrganizationId);
        await transaction.CommitAsync(cancellationToken);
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

    internal AuthResponse CreateSession(SmartHireUser user, AuthContext context, DateTimeOffset now, string auditCode)
    {
        var session = new StoredSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            MembershipId = context.MembershipId,
            MembershipVersion = context.MembershipVersion,
            CreatedAt = now,
            ExpiresAt = now.Add(RefreshLifetime)
        };
        database.RefreshSessions.Add(session);
        persistence.AddEvent(auditCode, true, user.Id, session.Id, context.OrganizationId);
        return Rotate(session, user, context, now);
    }

    private AuthResponse Rotate(StoredSession session, SmartHireUser user, AuthContext context, DateTimeOffset now)
    {
        context = context with { Permissions = provisioners.PermissionsFor(user.Id, context.Role) };
        var refreshToken = AuthPersistence.NewToken();
        database.RefreshTokens.Add(new StoredRefreshToken { Hash = AuthPersistence.Hash(refreshToken), SessionId = session.Id });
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

        var selected = await database.Memberships.Where(membership => membership.UserId == user.Id && membership.IsActive
                && (membershipId == null || membership.Id == membershipId))
            .OrderBy(membership => membership.Role == UserRole.Admin)
            .ThenBy(membership => membership.OrganizationId).ThenBy(membership => membership.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (selected is null)
        {
            return null;
        }

        return new AuthContext(selected.OrganizationId, selected.Id, selected.Role, AccountPermissions.ForRole(selected.Role), selected.DepartmentId)
        {
            MembershipVersion = selected.Version
        };
    }

    private static AuthContext CandidateContext() => new(null, null, UserRole.Candidate, []);

    private Task<Guid?> OrganizationForAsync(Guid? membershipId, CancellationToken cancellationToken) =>
        database.Memberships.Where(row => row.Id == membershipId).Select(row => (Guid?)row.OrganizationId)
            .SingleOrDefaultAsync(cancellationToken);

    private static Result<AuthResponse>.Failure Failure(string code) => new(code);
}
