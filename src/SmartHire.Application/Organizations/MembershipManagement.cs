using System.ComponentModel.DataAnnotations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;

namespace SmartHire.Application.Organizations;

public sealed record CreateMembershipRequest(Guid UserId, [Required] UserRole Role, Guid? DepartmentId = null);
public sealed record UpdateMembershipRequest([Required] UserRole Role, Guid? DepartmentId, [Range(1, int.MaxValue)] int Version);
public sealed record CreateOrganizationRequest([Required, StringLength(Organization.MaxNameLength)] string Name);

public interface IMembershipManagement
{
    Task<Result<OrganizationMembershipSummary>> CreateAsync(SessionActor actor, Guid organizationId, CreateMembershipRequest request,
        CancellationToken cancellationToken);
    Task<Result<OrganizationMembershipSummary>> UpdateAsync(SessionActor actor, Guid organizationId, Guid membershipId,
        UpdateMembershipRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> RevokeAsync(SessionActor actor, Guid organizationId, Guid membershipId, CancellationToken cancellationToken);
}
