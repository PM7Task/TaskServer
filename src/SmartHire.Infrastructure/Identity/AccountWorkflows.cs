using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AccountWorkflows(
    SmartHireDbContext database,
    UserManager<SmartHireUser> users,
    AuthSessions sessions,
    AuthPersistence persistence,
    IAccessTokenIssuer accessTokens,
    IAccountDelivery delivery,
    TimeProvider clock) : IAccountWorkflows
{
    private const string Invitation = "staff_invitation";
    private const string PasswordReset = "password_reset";

    public async Task<Result<InvitationReceipt>> InviteAsync(SessionActor actor, Guid organizationId, InviteStaffRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.OrganizationId != organizationId)
        {
            await persistence.RecordAsync("invitation_scope_denied", false, cancellationToken, actor.UserId, actor.SessionId,
                actor.OrganizationId);
            return new Result<InvitationReceipt>.Failure("not_found");
        }

        if (actor.Role != UserRole.Admin || request.Role is not (UserRole.Hr or UserRole.HiringManager or UserRole.Interviewer))
        {
            await persistence.RecordAsync("invitation_forbidden", false, cancellationToken, actor.UserId, actor.SessionId, organizationId);
            return new Result<InvitationReceipt>.Failure("invitation_forbidden");
        }

        if (!delivery.IsAvailable)
        {
            return new Result<InvitationReceipt>.Failure("service_unavailable");
        }

        var now = clock.GetUtcNow();
        var token = AuthPersistence.NewToken();
        var email = request.Email.Trim();
        var grant = new AccountGrant
        {
            Id = Guid.NewGuid(),
            Hash = AuthPersistence.Hash(token),
            Kind = Invitation,
            OrganizationId = organizationId,
            Role = request.Role,
            Email = email,
            CreatedAt = now,
            ExpiresAt = now.AddHours(48)
        };
        database.AccountGrants.Add(grant);
        await persistence.RecordAsync("invitation_created", true, cancellationToken, actor.UserId, actor.SessionId, organizationId);

        if (!await TryDeliverAsync(grant, email, token, cancellationToken))
        {
            return new Result<InvitationReceipt>.Failure("service_unavailable");
        }

        return new Result<InvitationReceipt>.Success(new InvitationReceipt(grant.Id, request.Role, grant.ExpiresAt));
    }

    public async Task<Result<AuthResponse>> AcceptInvitationAsync(AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        if (!accessTokens.IsConfigured)
        {
            return new Result<AuthResponse>.Failure("service_unavailable");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var hash = AuthPersistence.Hash(request.Token);
        var rows = await database.AccountGrants.FromSql(
            $"""SELECT * FROM account_grants WHERE "Hash" = {hash} AND "Kind" = {Invitation} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        var grant = rows.SingleOrDefault();
        if (grant?.Email is not string email || grant.OrganizationId is not Guid organizationId || grant.Role is not UserRole role
            || grant.ConsumedAt is not null || grant.ExpiresAt <= now)
        {
            return await RejectInvitationAsync();
        }

        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return await RejectInvitationAsync();
        }

        var emailKey = users.NormalizeEmail(email);
        var existingId = await database.Users.Where(user => user.NormalizedEmail == emailKey)
            .Select(user => (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken);
        var account = existingId is Guid id ? await persistence.LockUserAsync(id, cancellationToken) : null;
        try
        {
            if (account is null)
            {
                account = new SmartHireUser
                {
                    Id = Guid.NewGuid(),
                    Email = email,
                    UserName = email,
                    EmailConfirmed = true,
                    DisplayName = request.DisplayName.Trim(),
                    CreatedAt = now,
                    LockoutEnabled = true
                };
                if (!(await users.CreateAsync(account, request.Password)).Succeeded)
                {
                    return await RejectInvitationAsync(organizationId);
                }
            }
            else if (await users.IsLockedOutAsync(account) || !await users.CheckPasswordAsync(account, request.Password))
            {
                if (!await users.IsLockedOutAsync(account))
                {
                    await users.AccessFailedAsync(account);
                }

                return await RejectInvitationAsync(organizationId, account.Id);
            }

            var membership = await database.Memberships.SingleOrDefaultAsync(
                row => row.UserId == account.Id && row.OrganizationId == organizationId && row.Role == role,
                cancellationToken);
            if (membership is null)
            {
                membership = new Membership(Guid.NewGuid(), organizationId, account.Id, role);
                database.Memberships.Add(membership);
            }
            else if (!membership.IsActive)
            {
                if (membership.RevokedAt is DateTimeOffset revokedAt && grant.CreatedAt <= revokedAt)
                {
                    return await RejectInvitationAsync(organizationId, account.Id);
                }

                membership.Configure(role, membership.DepartmentId);
            }

            grant.ConsumedAt = now;
            var context = new AuthContext(organizationId, membership.Id, role, AccountPermissions.ForRole(role), membership.DepartmentId)
            {
                MembershipVersion = membership.Version
            };
            var response = sessions.CreateSession(account, context, now, "invitation_accepted");
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Result<AuthResponse>.Success(response);
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException
        { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(cancellationToken);
            database.ChangeTracker.Clear();
            await persistence.RecordAsync("invitation_rejected", false, cancellationToken, organizationId: organizationId);
            return new Result<AuthResponse>.Failure("invalid_invitation");
        }

        async Task<Result<AuthResponse>> RejectInvitationAsync(Guid? organization = null, Guid? userId = null)
        {
            await persistence.RecordAsync("invitation_rejected", false, cancellationToken, userId, organizationId: organization);
            await transaction.CommitAsync(cancellationToken);
            return new Result<AuthResponse>.Failure("invalid_invitation");
        }
    }

    public async Task<bool> StartPasswordResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        if (!delivery.IsAvailable)
        {
            return false;
        }

        var normalized = users.NormalizeEmail(request.Email.Trim());
        var userId = await database.Users.Where(row => row.NormalizedEmail == normalized)
            .Select(row => (Guid?)row.Id).SingleOrDefaultAsync(cancellationToken);
        if (userId is not Guid id)
        {
            await persistence.RecordAsync("password_reset_requested", true, cancellationToken);
            return true;
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await persistence.LockUserAsync(id, cancellationToken);
        if (user?.Email is not string email)
        {
            return true;
        }

        var now = clock.GetUtcNow();
        await InvalidatePasswordGrantsAsync(id, now, cancellationToken);
        var token = AuthPersistence.NewToken();
        var grant = new AccountGrant
        {
            Id = Guid.NewGuid(),
            Hash = AuthPersistence.Hash(token),
            Kind = PasswordReset,
            UserId = id,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(30)
        };
        database.AccountGrants.Add(grant);
        await persistence.RecordAsync("password_reset_requested", true, cancellationToken, id);
        await transaction.CommitAsync(cancellationToken);

        await TryDeliverAsync(grant, email, token, cancellationToken);
        return true;
    }

    public async Task<Result<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var hash = AuthPersistence.Hash(request.Token);
        var userId = await database.AccountGrants.Where(row => row.Hash == hash && row.Kind == PasswordReset)
            .Select(row => row.UserId).SingleOrDefaultAsync(cancellationToken);
        if (userId is not Guid id)
        {
            await persistence.RecordAsync("password_reset_rejected", false, cancellationToken);
            return new Result<bool>.Failure("invalid_reset_token");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var user = await persistence.LockUserAsync(id, cancellationToken);
        var now = clock.GetUtcNow();
        var grant = await database.AccountGrants.SingleOrDefaultAsync(row => row.Hash == hash && row.Kind == PasswordReset, cancellationToken);
        if (user is null || grant is null || grant.ConsumedAt is not null || grant.ExpiresAt <= now)
        {
            await persistence.RecordAsync("password_reset_rejected", false, cancellationToken, id);
            await transaction.CommitAsync(cancellationToken);
            return new Result<bool>.Failure("invalid_reset_token");
        }

        var identityToken = await users.GeneratePasswordResetTokenAsync(user);
        if (!(await users.ResetPasswordAsync(user, identityToken, request.NewPassword)).Succeeded)
        {
            await persistence.RecordAsync("password_reset_rejected", false, cancellationToken, id);
            await transaction.CommitAsync(cancellationToken);
            return new Result<bool>.Failure("password_policy");
        }

        if ((user.LockoutEnabled && !(await users.SetLockoutEndDateAsync(user, null)).Succeeded)
            || !(await users.ResetAccessFailedCountAsync(user)).Succeeded)
        {
            return new Result<bool>.Failure("service_unavailable");
        }

        await InvalidatePasswordGrantsAsync(id, now, cancellationToken);
        await database.RefreshSessions.Where(session => session.UserId == id && session.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.RevokedAt, now), cancellationToken);
        await persistence.RecordAsync("password_reset_completed", true, cancellationToken, id);
        await transaction.CommitAsync(cancellationToken);
        return new Result<bool>.Success(true);
    }

    private Task<int> InvalidatePasswordGrantsAsync(Guid id, DateTimeOffset now, CancellationToken cancellationToken) =>
        database.AccountGrants.Where(row => row.UserId == id && row.Kind == PasswordReset && row.ConsumedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ConsumedAt, now), cancellationToken);

    private async Task<bool> TryDeliverAsync(AccountGrant grant, string email, string token, CancellationToken cancellationToken)
    {
        try
        {
            await delivery.DeliverAsync(new AccountDelivery(grant.Kind, email, token, grant.ExpiresAt), cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            var now = clock.GetUtcNow();
            await database.AccountGrants.Where(row => row.Id == grant.Id && row.ConsumedAt == null)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.ConsumedAt, now), cancellationToken);
            await persistence.RecordAsync("account_delivery_failed", false, cancellationToken, grant.UserId,
                organizationId: grant.OrganizationId);
            return false;
        }
    }
}
