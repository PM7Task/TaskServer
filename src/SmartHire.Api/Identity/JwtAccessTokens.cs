using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;

namespace SmartHire.Api.Identity;

internal sealed class JwtAccessTokens(IOptions<AccessTokenOptions> options) : IAccessTokenIssuer
{
    private readonly AccessTokenOptions configuration = options.Value;

    public bool IsConfigured => configuration.CreateKey() is not null;

    public string Issue(Guid sessionId, AuthUser user, AuthContext context, DateTimeOffset now, TimeSpan lifetime)
    {
        var key = configuration.CreateKey() ?? throw new InvalidOperationException("JWT signing is not configured.");
        var claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
            [JwtRegisteredClaimNames.Sid] = sessionId.ToString(),
            [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            ["role"] = System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(context.Role.ToString()),
            ["permissions"] = context.Permissions
        };

        if (context.OrganizationId is Guid organizationId && context.MembershipId is Guid membershipId)
        {
            claims["organizationId"] = organizationId.ToString();
            claims["membershipId"] = membershipId.ToString();
        }
        if (context.DepartmentId is Guid departmentId)
        {
            claims["departmentId"] = departmentId.ToString();
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = configuration.Issuer,
            Audience = configuration.Audience,
            Claims = claims,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.Add(lifetime).UtcDateTime,
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        });
    }

    public static bool TryGetSession(ClaimsPrincipal? principal, out Guid sessionId, out Guid userId, out Guid? membershipId)
    {
        sessionId = Guid.Empty;
        userId = Guid.Empty;
        membershipId = null;
        var membership = principal?.FindFirstValue("membershipId");

        if (!Guid.TryParse(principal?.FindFirstValue(JwtRegisteredClaimNames.Sid), out sessionId)
            || !Guid.TryParse(principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId))
        {
            return false;
        }

        if (membership is not null)
        {
            if (!Guid.TryParse(membership, out var parsed))
            {
                return false;
            }

            membershipId = parsed;
        }

        return true;
    }

    public static SessionActor? GetActor(ClaimsPrincipal? principal)
    {
        if (!TryGetSession(principal, out var sessionId, out var userId, out var membershipId)
            || !Enum.TryParse<UserRole>(principal?.FindFirstValue("role"), ignoreCase: true, out var role) || !Enum.IsDefined(role))
        {
            return null;
        }

        var department = principal?.FindFirstValue("departmentId");
        Guid? departmentId = null;
        if (department is not null)
        {
            if (!Guid.TryParse(department, out var parsedDepartment) || parsedDepartment == Guid.Empty)
            {
                return null;
            }

            departmentId = parsedDepartment;
        }

        var organization = principal?.FindFirstValue("organizationId");
        if (organization is null)
        {
            return membershipId is null && departmentId is null && role == UserRole.Candidate
                ? new SessionActor(userId, sessionId, null, null, role) : null;
        }

        return Guid.TryParse(organization, out var organizationId) && membershipId is not null && role != UserRole.Candidate
            ? new SessionActor(userId, sessionId, organizationId, membershipId, role, departmentId)
            : null;
    }
}

internal sealed class AccessTokenOptions
{
    public string? SigningKey { get; set; }
    public string Issuer { get; set; } = "SmartHire.Api";
    public string Audience { get; set; } = "SmartHire.Android";

    public SymmetricSecurityKey? CreateKey()
    {
        if (string.IsNullOrWhiteSpace(SigningKey))
        {
            return null;
        }

        Span<byte> bytes = stackalloc byte[64];
        return Convert.TryFromBase64String(SigningKey, bytes, out var length) && length >= 32
            ? new SymmetricSecurityKey(bytes[..length].ToArray())
            : null;
    }
}
