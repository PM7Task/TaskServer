using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Identity;

[ApiController]
[Authorize]
[Route("api/v1/me/tasks")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MyTasksController(IMyTasks tasks) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<MyTask>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] bool overdueOnly = false)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await tasks.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize },
            overdueOnly, cancellationToken));
    }
}
