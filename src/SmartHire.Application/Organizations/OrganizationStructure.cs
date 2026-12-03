using System.ComponentModel.DataAnnotations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;

namespace SmartHire.Application.Organizations;

public sealed record UpdateOrganizationRequest([Required, StringLength(Organization.MaxNameLength)] string Name,
    [Range(1, int.MaxValue)] int Version);
public sealed record CreateDepartmentRequest([Required, StringLength(Department.MaxNameLength)] string Name, Guid? ParentId);
public sealed record UpdateDepartmentRequest([Required, StringLength(Department.MaxNameLength)] string Name, Guid? ParentId,
    [Range(1, int.MaxValue)] int Version);
public sealed record DepartmentSummary(Guid Id, Guid OrganizationId, Guid? ParentId, string Name, int Version, DateTimeOffset UpdatedAt);
public sealed record OrganizationMembershipSummary(Guid Id, Guid UserId, string DisplayName, UserRole Role, Guid? DepartmentId, int Version);

public interface IOrganizationStructure
{
    Task<OrganizationSummary> ProvisionAsync(SessionActor actor, CreateOrganizationRequest request, CancellationToken cancellationToken);
    Task<Result<OrganizationSummary>> UpdateAsync(SessionActor actor, Guid organizationId, UpdateOrganizationRequest request,
        CancellationToken cancellationToken);
    Task<Result<PagedResult<DepartmentSummary>>> ListDepartmentsAsync(SessionActor actor, Guid organizationId, PageRequest page,
        CancellationToken cancellationToken);
    Task<Result<PagedResult<OrganizationMembershipSummary>>> ListMembershipsAsync(SessionActor actor, Guid organizationId, PageRequest page,
        CancellationToken cancellationToken);
    Task<Result<DepartmentSummary>> CreateDepartmentAsync(SessionActor actor, Guid organizationId, CreateDepartmentRequest request,
        CancellationToken cancellationToken);
    Task<Result<DepartmentSummary>> UpdateDepartmentAsync(SessionActor actor, Guid organizationId, Guid departmentId,
        UpdateDepartmentRequest request, CancellationToken cancellationToken);
}
