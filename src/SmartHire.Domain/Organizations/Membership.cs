using SmartHire.Domain.Identity;

namespace SmartHire.Domain.Organizations;

public sealed class Membership
{
    private Membership() { }

    public Membership(Guid id, Guid organizationId, Guid userId, UserRole role)
    {
        if (id == Guid.Empty || organizationId == Guid.Empty || userId == Guid.Empty)
        {
            throw new ArgumentException("A membership requires its own, organization, and user identifiers.");
        }

        if (!Enum.IsDefined(role) || role == UserRole.Candidate)
        {
            throw new ArgumentOutOfRangeException(nameof(role), "Only staff roles belong to an organization.");
        }

        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        Role = role;
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid UserId { get; private set; }
    public UserRole Role { get; private set; }
}
