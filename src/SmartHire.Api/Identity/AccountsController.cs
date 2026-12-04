using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/me")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountsController(IAccountQueries queries, IAccountProfile profiles) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<MyAccount>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetMe(CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await queries.GetMeAsync(actor, cancellationToken);
        return result is null ? Unauthorized() : Ok(result);
    }

    [HttpPatch]
    [ProducesResponseType<MyAccount>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdateProfile(UpdateMyProfileRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToProfileResult(await profiles.UpdateAsync(actor, request, cancellationToken));
    }

    [HttpGet("preferences")]
    [ProducesResponseType<MyPreferences>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetPreferences(CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : Ok(await profiles.GetPreferencesAsync(actor, cancellationToken));
    }

    [HttpPatch("preferences")]
    [ProducesResponseType<MyPreferences>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdatePreferences(UpdateMyPreferencesRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToProfileResult(await profiles.UpdatePreferencesAsync(actor, request, cancellationToken));
    }

    [HttpGet("memberships")]
    [ProducesResponseType<PagedResult<MembershipSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListMemberships(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized()
            : Ok(await queries.ListMembershipsAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }

    private ObjectResult ToProfileResult<T>(Result<T> result)
    {
        if (result is Result<T>.Success success)
        {
            return Ok(success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        return ApiProblemDetails.ForCode(this, code switch
        {
            "unauthenticated" => StatusCodes.Status401Unauthorized,
            "forbidden" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status400BadRequest
        }, code);
    }
}
