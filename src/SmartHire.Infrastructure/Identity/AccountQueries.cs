using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AccountQueries(SmartHireDbContext database, OrganizationProvisioning provisioners) : IAccountQueries
{
    public async Task<MyAccount?> GetMeAsync(SessionActor actor, CancellationToken cancellationToken)
    {
        var user = await database.Users.Where(row => row.Id == actor.UserId)
            .Select(row => new AuthUser(row.Id, row.DisplayName)).SingleOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return null;
        }

        var permissions = provisioners.PermissionsFor(actor.UserId, actor.Role);
        var actions = new List<string>
        {
            "session.list", "session.revoke", "session.logout", "session.logoutAll",
            "profile.update", "preferences.read", "preferences.update"
        };
        if (actor.Role != UserRole.Candidate || await database.Memberships.AnyAsync(row => row.UserId == actor.UserId && row.IsActive, cancellationToken))
        {
            actions.Add("account.switchContext");
        }

        actions.AddRange(permissions);
        return new MyAccount(user, new AuthContext(actor.OrganizationId, actor.MembershipId, actor.Role, permissions, actor.DepartmentId), actions);
    }

    public Task<PagedResult<MembershipSummary>> ListMembershipsAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken)
    {
        var memberships = from membership in database.Memberships
                          where membership.UserId == actor.UserId && membership.IsActive
                          join organization in database.Organizations on membership.OrganizationId equals organization.Id
                          orderby organization.Name, membership.Id
                          select new MembershipSummary(membership.Id, organization.Id, organization.Name, membership.Role, membership.DepartmentId);
        return PageAsync(memberships, page, cancellationToken);
    }

    public Task<PagedResult<OrganizationSummary>> ListOrganizationsAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync(OrganizationsInContext(actor).OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new OrganizationSummary(row.Id, row.Name, row.Version, row.UpdatedAt)), page, cancellationToken);

    public Task<OrganizationSummary?> GetOrganizationAsync(SessionActor actor, Guid organizationId, CancellationToken cancellationToken) =>
        OrganizationsInContext(actor).Where(row => row.Id == organizationId)
            .Select(row => new OrganizationSummary(row.Id, row.Name, row.Version, row.UpdatedAt)).SingleOrDefaultAsync(cancellationToken);

    public Task<PagedResult<SecurityEventSummary>> ListSecurityEventsAsync(Guid organizationId, PageRequest page, CancellationToken cancellationToken) =>
        PageAsync(database.SecurityEvents.Where(row => row.OrganizationId == organizationId)
            .OrderByDescending(row => row.OccurredAt).ThenBy(row => row.Id)
            .Select(row => new SecurityEventSummary(row.Id, row.UserId, row.SessionId, row.Code, row.Succeeded, row.OccurredAt, row.TraceId)),
            page, cancellationToken);

    private IQueryable<SmartHire.Domain.Organizations.Organization> OrganizationsInContext(SessionActor actor) =>
        database.Organizations.Where(row => row.Id == actor.OrganizationId
            && database.Memberships.Any(membership => membership.Id == actor.MembershipId && membership.UserId == actor.UserId
                && membership.OrganizationId == row.Id && membership.Role == actor.Role && membership.IsActive));

    private static async Task<PagedResult<T>> PageAsync<T>(IQueryable<T> query, PageRequest page, CancellationToken cancellationToken)
    {
        var total = await query.LongCountAsync(cancellationToken);
        var offset = ((long)page.Page - 1) * page.PageSize;
        var rows = offset < total && offset <= int.MaxValue
            ? await query.Skip((int)offset).Take(page.PageSize).ToArrayAsync(cancellationToken)
            : [];
        return new PagedResult<T>(rows, page.Page, page.PageSize, total);
    }
}
