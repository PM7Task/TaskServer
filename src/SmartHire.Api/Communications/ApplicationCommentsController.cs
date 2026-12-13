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
[Route("api/v1/applications/{id:guid}/comments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class ApplicationCommentsController(IApplicationComments comments) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<ApplicationComment>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid id, [FromQuery] CommunicationListQuery query, CancellationToken cancellationToken)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        if (query.Sort is not (null or "createdAt" or "-createdAt"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        return this.ToHttpResult(await comments.ListAsync(actor, id, new(new PageRequest { Page = query.Page, PageSize = query.PageSize },
            query.Search, query.Sort == "createdAt"), cancellationToken));
    }

    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<ApplicationComment>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Create(Guid id, CreateApplicationCommentRequest request, CancellationToken cancellationToken) =>
        JwtAccessTokens.GetActor(User) is { } actor
            ? this.ToHttpResult(await comments.CreateAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created)
            : Unauthorized();
}
