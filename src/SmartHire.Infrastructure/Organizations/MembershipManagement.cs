using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Organizations;

internal sealed class MembershipManagement(SmartHireDbContext database, AuthPersistence audit, TimeProvider clock) : IMembershipManagement
{
    public async Task<Result<OrganizationMembershipSummary>> CreateAsync(SessionActor actor, Guid organizationId,
        CreateMembershipRequest request, CancellationToken cancellationToken)
    {
        if (PermissionError(actor, organizationId) is string error)
        {
            return new Result<OrganizationMembershipSummary>.Failure(error);
        }

        if (request.UserId == Guid.Empty || !IsDelegatable(request.Role))
        {
            return new Result<OrganizationMembershipSummary>.Failure("invalid_membership");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return new Result<OrganizationMembershipSummary>.Failure("not_found");
        }

        // The invitation flow is the entry point for people who have not joined this organization.
        var hasMembership = await database.Memberships.AnyAsync(
            row => row.OrganizationId == organizationId && row.UserId == request.UserId && row.IsActive, cancellationToken);
        if (!hasMembership)
        {
            return new Result<OrganizationMembershipSummary>.Failure("not_found");
        }

        if (!await IsDepartmentValidAsync(organizationId, request.DepartmentId, cancellationToken))
        {
            return new Result<OrganizationMembershipSummary>.Failure("invalid_department");
        }

        var membership = await database.Memberships.SingleOrDefaultAsync(
            row => row.OrganizationId == organizationId && row.UserId == request.UserId && row.Role == request.Role, cancellationToken);
        if (membership is { IsActive: true })
        {
            return new Result<OrganizationMembershipSummary>.Failure("membership_exists");
        }

        if (membership is null)
        {
            membership = new Membership(Guid.NewGuid(), organizationId, request.UserId, request.Role, request.DepartmentId);
            database.Memberships.Add(membership);
        }
        else
        {
            membership.Configure(request.Role, request.DepartmentId);
        }

        await audit.RecordAsync("membership_granted", true, cancellationToken, membership.UserId, actor.SessionId, organizationId);
        await transaction.CommitAsync(cancellationToken);
        return new Result<OrganizationMembershipSummary>.Success(await ToSummaryAsync(membership, cancellationToken));
    }

    public async Task<Result<OrganizationMembershipSummary>> UpdateAsync(SessionActor actor, Guid organizationId, Guid membershipId,
        UpdateMembershipRequest request, CancellationToken cancellationToken)
    {
        if (PermissionError(actor, organizationId) is string error)
        {
            return new Result<OrganizationMembershipSummary>.Failure(error);
        }

        if (!IsDelegatable(request.Role))
        {
            return new Result<OrganizationMembershipSummary>.Failure("invalid_membership");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return new Result<OrganizationMembershipSummary>.Failure("not_found");
        }

        var membership = await FindActiveAsync(organizationId, membershipId, cancellationToken);
        if (membership is null)
        {
            return new Result<OrganizationMembershipSummary>.Failure("not_found");
        }

        if (!IsDelegatable(membership.Role))
        {
            return new Result<OrganizationMembershipSummary>.Failure("forbidden");
        }

        if (membership.Version != request.Version)
        {
            return new Result<OrganizationMembershipSummary>.Failure("version_conflict");
        }

        if (!await IsDepartmentValidAsync(organizationId, request.DepartmentId, cancellationToken))
        {
            return new Result<OrganizationMembershipSummary>.Failure("invalid_department");
        }

        if (membership.Role != request.Role && await database.Memberships.AnyAsync(
            row => row.OrganizationId == organizationId && row.UserId == membership.UserId && row.Role == request.Role,
            cancellationToken))
        {
            return new Result<OrganizationMembershipSummary>.Failure("membership_exists");
        }

        if (membership.Configure(request.Role, request.DepartmentId))
        {
            await RevokeSessionsAsync(membership.Id, cancellationToken);
            await audit.RecordAsync("membership_updated", true, cancellationToken, membership.UserId, actor.SessionId, organizationId);
        }

        await transaction.CommitAsync(cancellationToken);
        return new Result<OrganizationMembershipSummary>.Success(await ToSummaryAsync(membership, cancellationToken));
    }

    public async Task<Result<bool>> RevokeAsync(SessionActor actor, Guid organizationId, Guid membershipId, CancellationToken cancellationToken)
    {
        if (PermissionError(actor, organizationId) is string error)
        {
            return new Result<bool>.Failure(error);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return new Result<bool>.Failure("not_found");
        }

        var membership = await database.Memberships.SingleOrDefaultAsync(
            row => row.Id == membershipId && row.OrganizationId == organizationId, cancellationToken);
        if (membership is null)
        {
            return new Result<bool>.Failure("not_found");
        }

        if (!IsDelegatable(membership.Role))
        {
            return new Result<bool>.Failure("forbidden");
        }

        if (membership.IsActive)
        {
            membership.Revoke(clock.GetUtcNow());
            await RevokeSessionsAsync(membership.Id, cancellationToken);
            await audit.RecordAsync("membership_revoked", true, cancellationToken, membership.UserId, actor.SessionId, organizationId);
        }

        await transaction.CommitAsync(cancellationToken);
        return new Result<bool>.Success(true);
    }

    private Task<Membership?> FindActiveAsync(Guid organizationId, Guid membershipId, CancellationToken cancellationToken) =>
        database.Memberships.SingleOrDefaultAsync(row => row.Id == membershipId && row.OrganizationId == organizationId && row.IsActive,
            cancellationToken);

    private Task<bool> IsDepartmentValidAsync(Guid organizationId, Guid? departmentId, CancellationToken cancellationToken) =>
        departmentId is null ? Task.FromResult(true) : database.Departments.AnyAsync(
            row => row.Id == departmentId && row.OrganizationId == organizationId, cancellationToken);

    private Task<int> RevokeSessionsAsync(Guid membershipId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return database.RefreshSessions.Where(row => row.MembershipId == membershipId && row.RevokedAt == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.RevokedAt, now), cancellationToken);
    }

    private async Task<OrganizationMembershipSummary> ToSummaryAsync(Membership membership, CancellationToken cancellationToken)
    {
        var displayName = await database.Users.Where(row => row.Id == membership.UserId).Select(row => row.DisplayName)
            .SingleAsync(cancellationToken);
        return new OrganizationMembershipSummary(membership.Id, membership.UserId, displayName, membership.Role,
            membership.DepartmentId, membership.Version);
    }

    private static bool IsDelegatable(UserRole role) => role is UserRole.Hr or UserRole.HiringManager or UserRole.Interviewer;

    private static string? PermissionError(SessionActor actor, Guid organizationId) =>
        actor.OrganizationId != organizationId ? "not_found" : actor.Role == UserRole.Admin ? null : "forbidden";
}
