using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

internal static partial class AuthConfiguration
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
        services.AddSingleton(provider => new OrganizationProvisioning(provider.GetRequiredService<IConfiguration>()
            .GetSection("OrganizationProvisioning:UserIds").Get<Guid[]>() ?? []));
        services.AddSingleton<IAuthorizationHandler, ProvisionOrganizationHandler>();
        services.AddAuthorizationBuilder()
            .AddPolicy(AccountPermissions.ReadOrganization, policy => policy.RequireClaim("permissions", AccountPermissions.ReadOrganization))
            .AddPolicy(AccountPermissions.ProvisionOrganization, policy => policy.RequireAuthenticatedUser()
                .AddRequirements(new ProvisionOrganizationRequirement()))
            .AddPolicy(AccountPermissions.ReadSecurityEvents, policy => policy.RequireClaim("permissions", AccountPermissions.ReadSecurityEvents));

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
                    OnAuthenticationFailed = context =>
                    {
                        LogSecurityEvent(context.HttpContext, "bearer_invalid");
                        return Task.CompletedTask;
                    },
                    OnForbidden = context =>
                    {
                        LogSecurityEvent(context.HttpContext, "permission_denied");
                        return Task.CompletedTask;
                    },
                    OnTokenValidated = async context =>
                    {
                        var sessions = context.HttpContext.RequestServices.GetRequiredService<IAuthSessions>();
                        var actor = JwtAccessTokens.GetActor(context.Principal);
                        if (actor is null
                            || !await sessions.IsActiveAsync(actor, context.HttpContext.RequestAborted))
                        {
                            LogSecurityEvent(context.HttpContext, "bearer_session_inactive");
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
                LogSecurityEvent(context.HttpContext, "auth_rate_limited");
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
            };
        });
    }

    private static void LogSecurityEvent(HttpContext context, string code)
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SmartHire.Security");
        LogSecurityEvent(logger, code, context.TraceIdentifier);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Authentication security event {Code} ({TraceId})")]
    private static partial void LogSecurityEvent(ILogger logger, string code, string traceId);

    private sealed class ProvisionOrganizationRequirement : IAuthorizationRequirement;

    private sealed class ProvisionOrganizationHandler(OrganizationProvisioning provisioners)
        : AuthorizationHandler<ProvisionOrganizationRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ProvisionOrganizationRequirement requirement)
        {
            if (JwtAccessTokens.GetActor(context.User) is { OrganizationId: not null } actor
                && provisioners.Allows(actor.UserId, actor.Role))
            {
                context.Succeed(requirement);
            }

            return Task.CompletedTask;
        }
    }
}
