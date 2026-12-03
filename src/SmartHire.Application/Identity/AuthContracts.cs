using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RegisterRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128, MinimumLength = 12)] string Password,
    [Required, StringLength(160)] string DisplayName);

public sealed record LoginRequest(
    [Required, EmailAddress, StringLength(254)] string Email,
    [Required, StringLength(128)] string Password,
    Guid? MembershipId = null);

public sealed record RefreshRequest([Required, StringLength(43, MinimumLength = 43)] string RefreshToken);

public sealed record SwitchContextRequest(Guid? MembershipId);

public sealed record AuthUser(Guid Id, string DisplayName);

public sealed record AuthContext(Guid? OrganizationId, Guid? MembershipId, UserRole Role, IReadOnlyList<string> Permissions,
    Guid? DepartmentId = null)
{
    [JsonIgnore]
    public int? MembershipVersion { get; init; }
}

public sealed record AuthResponse(string AccessToken, string RefreshToken, int ExpiresIn, AuthUser User, AuthContext Context);

public sealed record SessionSummary(Guid Id, Guid? MembershipId, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, bool Current);

public interface IAccessTokenIssuer
{
    bool IsConfigured { get; }
    string Issue(Guid sessionId, AuthUser user, AuthContext context, DateTimeOffset now, TimeSpan lifetime);
}

public interface IAuthSessions
{
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken);
    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, CancellationToken cancellationToken);
    Task<Result<AuthResponse>> RefreshAsync(RefreshRequest request, CancellationToken cancellationToken);
    Task<Result<AuthResponse>> SwitchAsync(Guid sessionId, Guid userId, Guid? currentMembershipId, Guid? membershipId, CancellationToken cancellationToken);
    Task<bool> IsActiveAsync(SessionActor actor, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(Guid sessionId, SessionActor actor, CancellationToken cancellationToken);
    Task RevokeAllAsync(SessionActor actor, CancellationToken cancellationToken);
    Task<PagedResult<SessionSummary>> ListAsync(Guid sessionId, Guid userId, PageRequest page, CancellationToken cancellationToken);
}
