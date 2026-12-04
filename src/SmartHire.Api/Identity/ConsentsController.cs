using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/me/consents")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ConsentsController(IAccountConsents consents) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<ConsentSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : Ok(await consents.ListAsync(actor.UserId,
            new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }

    [HttpPost]
    [ProducesResponseType<ConsentSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ConsentSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Grant(GrantConsentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await consents.GrantAsync(actor, request, cancellationToken);
        if (result is Result<ConsentGrant>.Success success)
        {
            return StatusCode(success.Value.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK, success.Value.Consent);
        }

        var code = ((Result<ConsentGrant>.Failure)result).Code;
        return ApiProblemDetails.ForCode(this, code == "unauthenticated" ? StatusCodes.Status401Unauthorized : StatusCodes.Status409Conflict, code);
    }

    [HttpPost("{id:guid}/revoke")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return await consents.RevokeAsync(actor, id, cancellationToken) ? NoContent() : NotFound();
    }
}
