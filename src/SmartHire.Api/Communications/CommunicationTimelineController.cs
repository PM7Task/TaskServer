using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;

namespace SmartHire.Api.Communications;

[ApiController]
[Authorize]
[Route("api/v1/applications/{id:guid}/communications/timeline")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class CommunicationTimelineController(ICommunicationTimeline timeline) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<CommunicationEvent>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Read(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] string? sort = null)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        if (sort is not (null or "occurredAt" or "-occurredAt"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        return this.ToHttpResult(await timeline.ReadAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize },
            sort == "occurredAt", cancellationToken));
    }
}
