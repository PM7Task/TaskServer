using SmartHire.Domain.Identity;

namespace SmartHire.Domain.Organizations;

public sealed class Membership
{
    private Membership() { }

    public Membership(Guid id, Guid organizationId, Guid userId, UserRole role, Guid? departmentId = null)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty || userId == Guid.Empty)
        {
            throw new ArgumentException("A membership requires its own, organization, and user identifiers.");
        }

        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        ValidateScope(role, departmentId);
        Role = role;
        DepartmentId = departmentId;
        IsActive = true;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public UserRole Role { get; private set; }
    public Guid? DepartmentId { get; private set; }
    public bool IsActive { get; private set; }
    public int Version { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    public bool Configure(UserRole role, Guid? departmentId)
    {
        ValidateScope(role, departmentId);
        if (IsActive && Role == role && DepartmentId == departmentId)
        {
            return false;
        }

        Version = checked(Version + 1);
        IsActive = true;
        RevokedAt = null;
        Role = role;
        DepartmentId = departmentId;
        return true;
    }

    public void Revoke(DateTimeOffset now)
    {
        if (IsActive)
        {
            Version = checked(Version + 1);
            IsActive = false;
            RevokedAt = now.ToUniversalTime();
        }
    }

    private static void ValidateScope(UserRole role, Guid? departmentId)
    {
        if (!Enum.IsDefined(role) || role == UserRole.Candidate)
        {
            throw new ArgumentOutOfRangeException(nameof(role), "Only staff roles belong to an organization.");
        }

        if (departmentId == Guid.Empty || (role == UserRole.Admin && departmentId is not null))
        {
            throw new ArgumentException("Invalid membership department.", nameof(departmentId));
        }
    }
}
