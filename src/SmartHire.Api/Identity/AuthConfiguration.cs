using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;

namespace SmartHire.Api.Identity;

internal static class AuthConfiguration
{
    public const string RateLimitPolicy = "auth";

    public static void AddSmartHireAuth(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<AccessTokenOptions>().BindConfiguration("Auth")
            .Validate(options => !string.IsNullOrWhiteSpace(options.Issuer) && !string.IsNullOrWhiteSpace(options.Audience)
                && (string.IsNullOrWhiteSpace(options.SigningKey) || options.CreateKey() is not null),
                "Auth must set issuer and audience. A signing key must contain 32–64 base64-encoded bytes.")
            .ValidateOnStart();
        services.AddSingleton<IAccessTokenIssuer, JwtAccessTokens>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddAuthorization();

        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme).Configure<IOptions<AccessTokenOptions>>(
            (options, configuration) =>
            {
                var settings = configuration.Value;
                var key = settings.CreateKey();
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = settings.Issuer,
                    ValidAudience = settings.Audience,
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    RequireSignedTokens = true,
                    ClockSkew = TimeSpan.Zero,
                    IssuerSigningKey = key,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    RoleClaimType = "role"
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = async context =>
                    {
                        var sessions = context.HttpContext.RequestServices.GetRequiredService<IAuthSessions>();
                        var organization = context.Principal?.FindFirst("organizationId")?.Value;
                        var organizationId = Guid.TryParse(organization, out var parsed) ? (Guid?)parsed : null;
                        var role = context.Principal?.FindFirst("role")?.Value;
                        if (!JwtAccessTokens.TryGetSession(context.Principal, out var sessionId, out var userId, out var membershipId)
                            || !Enum.TryParse<UserRole>(role, ignoreCase: true, out var userRole)
                            || (organization is not null && organizationId is null)
                            || !await sessions.IsActiveAsync(sessionId, userId, membershipId, organizationId, userRole,
                                context.HttpContext.RequestAborted))
                        {
                            context.Fail("The session is inactive.");
                        }
                    }
                };
            });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 30,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0
                }));
            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
            };
        });
    }
}
