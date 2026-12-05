using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Applications;

[ApiController]
[Authorize]
[Route("api/v1/templates/pipeline")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class PipelineTemplatesController(IPipelineTemplates templates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<PipelineTemplateSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => templates.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<PipelineTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken, [FromQuery, Range(1, int.MaxValue)] int? version = null) =>
        ForActorAsync(actor => templates.GetAsync(actor, id, version, cancellationToken));

    [HttpPost]
    [RequestSizeLimit(128 * 1024)]
    [ProducesResponseType<PipelineTemplateDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(PipelineTemplateDraft request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await templates.CreateAsync(actor, request, cancellationToken);
        return result is Result<PipelineTemplateDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value)
            : this.ToHttpResult(result);
    }

    [HttpPatch("{id:guid}")]
    [RequestSizeLimit(128 * 1024)]
    [ProducesResponseType<PipelineTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Update(Guid id, UpdatePipelineTemplateRequest request, CancellationToken cancellationToken) =>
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
