using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/me")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AccountsController(IAccountQueries queries) : ControllerBase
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
}
