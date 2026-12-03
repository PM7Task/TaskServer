using SmartHire.Domain.Identity;

namespace SmartHire.Application.Identity;

public sealed class OrganizationProvisioning(IEnumerable<Guid> userIds)
{
    private readonly HashSet<Guid> allowed = userIds.ToHashSet();

    public bool Allows(Guid userId, UserRole role) => role == UserRole.Admin && allowed.Contains(userId);

    public IReadOnlyList<string> PermissionsFor(Guid userId, UserRole role) =>
        Allows(userId, role)
            ? [.. AccountPermissions.ForRole(role), AccountPermissions.ProvisionOrganization]
            : AccountPermissions.ForRole(role);
}
