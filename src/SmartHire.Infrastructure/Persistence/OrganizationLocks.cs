using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal static class OrganizationLocks
{
    public static async Task<Organization?> LockOrganizationAsync(this SmartHireDbContext database, Guid organizationId,
        CancellationToken cancellationToken)
    {
        // Serialize writes that depend on an organization's current authorization and vacancy state.
        var rows = await database.Organizations.FromSql($"SELECT * FROM organizations WHERE id = {organizationId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }
}
