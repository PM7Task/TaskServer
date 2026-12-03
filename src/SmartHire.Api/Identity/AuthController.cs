using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/auth")]
public sealed class AuthController(IAuthSessions sessions, IAccountWorkflows workflows) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [HttpPost("register")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken) =>
        TokenResponse(await sessions.RegisterAsync(request, cancellationToken), StatusCodes.Status201Created);

    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [HttpPost("login")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken) =>
        TokenResponse(await sessions.LoginAsync(request, cancellationToken));

    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [HttpPost("refresh")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken cancellationToken) =>
        TokenResponse(await sessions.RefreshAsync(request, cancellationToken));

    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [HttpPost("accept-invitation")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> AcceptInvitation(AcceptInvitationRequest request, CancellationToken cancellationToken) =>
        TokenResponse(await workflows.AcceptInvitationAsync(request, cancellationToken));

    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpPost("forgot-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken) =>
        await workflows.StartPasswordResetAsync(request, cancellationToken)
            ? NoContent() : Problem(statusCode: StatusCodes.Status503ServiceUnavailable);

    [AllowAnonymous]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var result = await workflows.ResetPasswordAsync(request, cancellationToken);
        if (result is Result<bool>.Success)
        {
            return NoContent();
        }

        var code = ((Result<bool>.Failure)result).Code;
        var status = code == "service_unavailable" ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status400BadRequest;
        return ApiProblemDetails.ForCode(this, status, code);
    }

    [HttpPost("switch-context")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> SwitchContext(SwitchContextRequest request, CancellationToken cancellationToken)
    {
        if (!JwtAccessTokens.TryGetSession(User, out var sessionId, out var userId, out var currentMembershipId))
        {
            return Unauthorized();
        }

        return TokenResponse(await sessions.SwitchAsync(sessionId, userId, currentMembershipId, request.MembershipId, cancellationToken));
    }

    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        await sessions.RevokeAsync(actor.SessionId, actor, cancellationToken);
        return NoContent();
    }

    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        await sessions.RevokeAllAsync(actor, cancellationToken);
        return NoContent();
    }

    [HttpGet("sessions")]
    [ProducesResponseType<PagedResult<SessionSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListSessions(
        CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        if (!JwtAccessTokens.TryGetSession(User, out var sessionId, out var userId, out _))
        {
            return Unauthorized();
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(await sessions.ListAsync(sessionId, userId, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }

    [HttpDelete("sessions/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeSession(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return await sessions.RevokeAsync(id, actor, cancellationToken) ? NoContent() : NotFound();
    }

    private ObjectResult TokenResponse(Result<AuthResponse> result, int successStatus = StatusCodes.Status200OK)
    {
        Response.Headers.CacheControl = "no-store";
        if (result is Result<AuthResponse>.Success success)
        {
            return StatusCode(successStatus, success.Value);
        }

        var code = ((Result<AuthResponse>.Failure)result).Code;
        var status = code switch
        {
            "service_unavailable" => StatusCodes.Status503ServiceUnavailable,
            "registration_failed" or "invalid_invitation" => StatusCodes.Status400BadRequest,
            "context_required" or "context_forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status401Unauthorized
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
