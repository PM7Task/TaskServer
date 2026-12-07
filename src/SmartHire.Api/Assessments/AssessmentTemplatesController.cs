using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Assessments;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;

namespace SmartHire.Api.Assessments;

[ApiController]
[Authorize]
[Route("api/v1/templates/assessment")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class AssessmentTemplatesController(IAssessmentTemplates templates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<AssessmentTemplateSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null,
        [FromQuery] AssessmentType? type = null)
    {
        AssessmentTemplateSort? order = sort switch
        {
            null or "-updatedAt" => AssessmentTemplateSort.Recent,
            "updatedAt" => AssessmentTemplateSort.Oldest,
            "name" => AssessmentTemplateSort.Name,
            "-name" => AssessmentTemplateSort.NameDescending,
            _ => null
        };
        return order.HasValue
            ? ForActorAsync(actor => templates.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, search, order.Value,
                type, cancellationToken))
            : Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AssessmentTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken, [FromQuery, Range(1, int.MaxValue)] int? version = null) =>
        ForActorAsync(actor => templates.GetAsync(actor, id, version, cancellationToken));

    [HttpPost]
    [RequestSizeLimit(1024 * 1024)]
    [ProducesResponseType<AssessmentTemplateDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Create(AssessmentTemplateDraft request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await templates.CreateAsync(actor, request, cancellationToken);
        return result is Result<AssessmentTemplateDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value)
            : this.ToHttpResult(result);
    }

    [HttpPatch("{id:guid}")]
    [RequestSizeLimit(1024 * 1024)]
    [ProducesResponseType<AssessmentTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Update(Guid id, UpdateAssessmentTemplateRequest request, CancellationToken cancellationToken) =>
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
