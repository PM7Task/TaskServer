using System.ComponentModel.DataAnnotations;
using SmartHire.Application.Common;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Identity;

public sealed record InviteStaffRequest([Required, EmailAddress, StringLength(254)] string Email, UserRole Role);
public sealed record InvitationReceipt(Guid Id, UserRole Role, DateTimeOffset ExpiresAt);
public sealed record AcceptInvitationRequest(
    [Required, StringLength(43, MinimumLength = 43)] string Token,
    [Required, StringLength(128)] string Password,
    [Required, StringLength(160)] string DisplayName);
public sealed record ForgotPasswordRequest([Required, EmailAddress, StringLength(254)] string Email);
public sealed record ResetPasswordRequest(
    [Required, StringLength(43, MinimumLength = 43)] string Token,
    [Required, StringLength(128, MinimumLength = 12)] string NewPassword);

public sealed record SessionActor(Guid UserId, Guid SessionId, Guid? OrganizationId, Guid? MembershipId, UserRole Role,
    Guid? DepartmentId = null);
public sealed record MyAccount(AuthUser User, AuthContext Context, IReadOnlyList<string> AllowedActions,
    CandidateProfileSummary? CandidateProfile = null);
public sealed record MembershipSummary(Guid Id, Guid OrganizationId, string OrganizationName, UserRole Role, Guid? DepartmentId = null);
public sealed record SecurityEventSummary(Guid Id, Guid? UserId, Guid? SessionId, string Code, bool Succeeded,
    DateTimeOffset OccurredAt, string? TraceId);
public sealed record OrganizationSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);

public interface IAccountWorkflows
{
    Task<Result<InvitationReceipt>> InviteAsync(SessionActor actor, Guid organizationId, InviteStaffRequest request, CancellationToken cancellationToken);
    Task<Result<AuthResponse>> AcceptInvitationAsync(AcceptInvitationRequest request, CancellationToken cancellationToken);
    Task<bool> StartPasswordResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken cancellationToken);
}

public interface IAccountQueries
{
    Task<MyAccount?> GetMeAsync(SessionActor actor, CancellationToken cancellationToken);
    Task<PagedResult<MembershipSummary>> ListMembershipsAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken);
    Task<PagedResult<OrganizationSummary>> ListOrganizationsAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken);
    Task<OrganizationSummary?> GetOrganizationAsync(SessionActor actor, Guid organizationId, CancellationToken cancellationToken);
    Task<PagedResult<SecurityEventSummary>> ListSecurityEventsAsync(Guid organizationId, PageRequest page, CancellationToken cancellationToken);
}

public sealed record AccountDelivery(string Kind, string Recipient, string Token, DateTimeOffset ExpiresAt);

public interface IAccountDelivery
{
    bool IsAvailable { get; }
    Task DeliverAsync(AccountDelivery delivery, CancellationToken cancellationToken);
}

public static class AccountPermissions
{
    public const string ReadOrganization = "organization.read";
    public const string InviteStaff = "organization.inviteStaff";
    public const string ManageOrganization = "organization.manage";
    public const string ProvisionOrganization = "organization.provision";
    public const string ReadSecurityEvents = "securityEvents.read";

    public static IReadOnlyList<string> ForRole(UserRole role) => role switch
    {
        UserRole.Candidate => [],
        UserRole.Admin => [ReadOrganization, ManageOrganization, InviteStaff, ReadSecurityEvents],
        _ => [ReadOrganization]
    };
}
