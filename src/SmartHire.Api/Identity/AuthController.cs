using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/auth")]
public sealed class AuthController(IAuthSessions sessions) : ControllerBase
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
        if (!JwtAccessTokens.TryGetSession(User, out var sessionId, out var userId, out _))
        {
            return Unauthorized();
        }

        await sessions.RevokeAsync(sessionId, userId, cancellationToken);
        return NoContent();
    }

    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        if (!JwtAccessTokens.TryGetSession(User, out _, out var userId, out _))
        {
            return Unauthorized();
        }

        await sessions.RevokeAllAsync(userId, cancellationToken);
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
        if (!JwtAccessTokens.TryGetSession(User, out _, out var userId, out _))
        {
            return Unauthorized();
        }

        return await sessions.RevokeAsync(id, userId, cancellationToken) ? NoContent() : NotFound();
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
            "registration_failed" => StatusCodes.Status400BadRequest,
            "context_required" or "context_forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status401Unauthorized
        };
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
