using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Communications;

[ApiController]
[Authorize]
[Route("api/v1/templates/message")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class MessageTemplatesController(IMessageTemplates templates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<MessageTemplateSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List([FromQuery] PageRequest page, CancellationToken cancellationToken,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null) =>
        sort is null or "-updatedAt" or "updatedAt"
            ? ForActorAsync(actor => templates.ListAsync(actor, page, search, sort == "updatedAt", cancellationToken))
            : Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<MessageTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken, [FromQuery, Range(1, int.MaxValue)] int? version = null) =>
        ForActorAsync(actor => templates.GetAsync(actor, id, version, cancellationToken));

    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<MessageTemplateDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Create(MessageTemplateDraft request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await templates.CreateAsync(actor, request, cancellationToken);
        return result is Result<MessageTemplateDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value) : this.ToHttpResult(result);
    }

    [HttpPatch("{id:guid}")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<MessageTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Update(Guid id, UpdateMessageTemplateRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => templates.UpdateAsync(actor, id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Archive(Guid id, [FromQuery, Range(1, int.MaxValue)] int version, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await templates.ArchiveAsync(actor, id, version, cancellationToken);
        return result is Result<bool>.Success ? NoContent() : this.ToHttpResult(result);
    }

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await run(actor));
    }
}
