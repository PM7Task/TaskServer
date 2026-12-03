using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Organizations;

internal sealed class OrganizationStructure(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IOrganizationStructure
{
    public async Task<OrganizationSummary> ProvisionAsync(SessionActor actor, CreateOrganizationRequest request, CancellationToken cancellationToken)
    {
        var organization = new Organization(Guid.NewGuid(), request.Name, clock.GetUtcNow());
        database.Organizations.Add(organization);
        database.Memberships.Add(new Membership(Guid.NewGuid(), organization.Id, actor.UserId, UserRole.Admin));
        await audit.RecordAsync("organization_provisioned", true, cancellationToken, actor.UserId, actor.SessionId, organization.Id);
        return new OrganizationSummary(organization.Id, organization.Name, organization.Version, organization.UpdatedAt);
    }

    public async Task<Result<OrganizationSummary>> UpdateAsync(SessionActor actor, Guid organizationId, UpdateOrganizationRequest request,
        CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<OrganizationSummary>.Failure(error);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var organization = await database.LockOrganizationAsync(organizationId, cancellationToken);
        if (organization is null)
        {
            return new Result<OrganizationSummary>.Failure("not_found");
        }

        if (organization.Version != request.Version)
        {
            return new Result<OrganizationSummary>.Failure("version_conflict");
        }

        organization.Rename(request.Name, clock.GetUtcNow());
        await audit.RecordAsync("organization_updated", true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
        await transaction.CommitAsync(cancellationToken);
        return new Result<OrganizationSummary>.Success(new OrganizationSummary(organization.Id, organization.Name, organization.Version, organization.UpdatedAt));
    }

    public async Task<Result<PagedResult<DepartmentSummary>>> ListDepartmentsAsync(SessionActor actor, Guid organizationId, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (actor.OrganizationId != organizationId)
        {
            return new Result<PagedResult<DepartmentSummary>>.Failure("not_found");
        }

        var departments = database.Departments.Where(row => row.OrganizationId == organizationId);
        if (actor.DepartmentId is Guid departmentId)
        {
            var subtree = database.Database.SqlQuery<Guid>($"""
                WITH RECURSIVE subtree(id) AS (
                  SELECT id FROM departments WHERE organization_id = {organizationId} AND id = {departmentId}
                  UNION
                  SELECT department.id FROM departments department
                    JOIN subtree parent ON department.parent_id = parent.id
                    WHERE department.organization_id = {organizationId}
                )
                SELECT id AS "Value" FROM subtree
                """);
            departments = departments.Where(row => subtree.Contains(row.Id));
        }

        var query = departments
            .OrderBy(row => row.Name).ThenBy(row => row.Id)
            .Select(row => new DepartmentSummary(row.Id, row.OrganizationId, row.Id == actor.DepartmentId ? null : row.ParentId,
                row.Name, row.Version, row.UpdatedAt));
        return await ToPageAsync(query, page, cancellationToken);
    }

    public async Task<Result<PagedResult<OrganizationMembershipSummary>>> ListMembershipsAsync(SessionActor actor, Guid organizationId,
        PageRequest page, CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<PagedResult<OrganizationMembershipSummary>>.Failure(error);
        }

        var query = from membership in database.Memberships
                    where membership.OrganizationId == organizationId && membership.IsActive
                    join user in database.Users on membership.UserId equals user.Id
                    orderby user.DisplayName, membership.Id
                    select new OrganizationMembershipSummary(membership.Id, membership.UserId, user.DisplayName, membership.Role,
                        membership.DepartmentId, membership.Version);
        return await ToPageAsync(query, page, cancellationToken);
    }

    public async Task<Result<DepartmentSummary>> CreateDepartmentAsync(SessionActor actor, Guid organizationId, CreateDepartmentRequest request,
        CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<DepartmentSummary>.Failure(error);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return new Result<DepartmentSummary>.Failure("not_found");
        }

        if (request.ParentId is Guid parentId && !await DepartmentExistsAsync(organizationId, parentId, cancellationToken))
        {
            return new Result<DepartmentSummary>.Failure("invalid_parent_department");
        }

        var department = new Department(Guid.NewGuid(), organizationId, request.Name, request.ParentId, clock.GetUtcNow());
        database.Departments.Add(department);
        await audit.RecordAsync("department_created", true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
        await transaction.CommitAsync(cancellationToken);
        return new Result<DepartmentSummary>.Success(ToSummary(department));
    }

    public async Task<Result<DepartmentSummary>> UpdateDepartmentAsync(SessionActor actor, Guid organizationId, Guid departmentId,
        UpdateDepartmentRequest request, CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<DepartmentSummary>.Failure(error);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null)
        {
            return new Result<DepartmentSummary>.Failure("not_found");
        }

        var department = await database.Departments.SingleOrDefaultAsync(
            row => row.Id == departmentId && row.OrganizationId == organizationId, cancellationToken);
        if (department is null)
        {
            return new Result<DepartmentSummary>.Failure("not_found");
        }

        if (department.Version != request.Version)
        {
            return new Result<DepartmentSummary>.Failure("version_conflict");
        }

        if (request.ParentId is Guid parentId)
        {
            if (!await DepartmentExistsAsync(organizationId, parentId, cancellationToken))
            {
                return new Result<DepartmentSummary>.Failure("invalid_parent_department");
            }

            if (await CreatesCycleAsync(organizationId, departmentId, parentId, cancellationToken))
            {
                return new Result<DepartmentSummary>.Failure("department_cycle");
            }
        }

        department.Update(request.Name, request.ParentId, clock.GetUtcNow());
        await audit.RecordAsync("department_updated", true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
        await transaction.CommitAsync(cancellationToken);
        return new Result<DepartmentSummary>.Success(ToSummary(department));
    }

    private Task<bool> DepartmentExistsAsync(Guid organizationId, Guid departmentId, CancellationToken cancellationToken) =>
        database.Departments.AnyAsync(row => row.OrganizationId == organizationId && row.Id == departmentId, cancellationToken);

    private Task<bool> CreatesCycleAsync(Guid organizationId, Guid departmentId, Guid proposedParentId, CancellationToken cancellationToken) =>
        database.Database.SqlQuery<Guid>($"""
            WITH RECURSIVE ancestors(id, parent_id) AS (
              SELECT id, parent_id FROM departments WHERE organization_id = {organizationId} AND id = {proposedParentId}
              UNION
              SELECT node.id, node.parent_id FROM departments node
                JOIN ancestors path ON node.id = path.parent_id
                WHERE node.organization_id = {organizationId}
            )
            SELECT id AS "Value" FROM ancestors
            """).AnyAsync(id => id == departmentId, cancellationToken);

    private static string? MutationError(SessionActor actor, Guid organizationId) =>
        actor.OrganizationId != organizationId ? "not_found" : actor.Role == UserRole.Admin ? null : "forbidden";

    private static DepartmentSummary ToSummary(Department department) =>
        new(department.Id, department.OrganizationId, department.ParentId, department.Name, department.Version, department.UpdatedAt);

    private static async Task<Result<PagedResult<T>>> ToPageAsync<T>(IQueryable<T> query, PageRequest request, CancellationToken cancellationToken)
    {
        var total = await query.LongCountAsync(cancellationToken);
        var offset = ((long)request.Page - 1) * request.PageSize;
        var items = offset < total && offset <= int.MaxValue
            ? await query.Skip((int)offset).Take(request.PageSize).ToArrayAsync(cancellationToken)
            : [];
        return new Result<PagedResult<T>>.Success(new PagedResult<T>(items, request.Page, request.PageSize, total));
    }
}
