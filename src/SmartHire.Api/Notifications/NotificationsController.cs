using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Notifications;

namespace SmartHire.Api.Notifications;

[ApiController]
[Authorize]
[Route("api/v1/notifications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
public sealed class NotificationsController(INotificationInbox inbox) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<Notification>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : Ok(await inbox.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }
}
