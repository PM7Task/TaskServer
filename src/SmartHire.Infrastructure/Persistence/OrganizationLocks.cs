using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal static class OrganizationLocks
{
    public static async Task<Organization?> LockOrganizationAsync(this SmartHireDbContext database, Guid organizationId,
        CancellationToken cancellationToken)
    {
        // Serialize writes to an organization's department graph and memberships.
        var rows = await database.Organizations.FromSql($"SELECT * FROM organizations WHERE id = {organizationId} FOR UPDATE")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }
}
