using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal static class DepartmentScope
{
    public static IQueryable<Department> DepartmentsInScope(this SmartHireDbContext database, Guid organizationId, Guid? rootId)
    {
        var departments = database.Departments.Where(row => row.OrganizationId == organizationId);
        if (rootId is not Guid departmentId)
        {
            return departments;
        }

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
        return departments.Where(row => subtree.Contains(row.Id));
    }
}
