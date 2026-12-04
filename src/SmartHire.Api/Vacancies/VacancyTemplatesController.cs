using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;

namespace SmartHire.Api.Vacancies;

[ApiController]
[Authorize]
[Route("api/v1/templates/vacancy")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class VacancyTemplatesController(IVacancyTemplates templates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<VacancyTemplateSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null)
    {
        VacancyTemplateSort? order = sort switch
        {
            null or "-updatedAt" => VacancyTemplateSort.Recent,
            "updatedAt" => VacancyTemplateSort.Oldest,
            "name" => VacancyTemplateSort.Name,
            "-name" => VacancyTemplateSort.NameDescending,
            _ => null
        };
        if (order is null)
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        return ForActorAsync(actor => templates.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, search?.Trim(),
            order.Value, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<VacancyTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken, [FromQuery, Range(1, int.MaxValue)] int? version = null) =>
        ForActorAsync(actor => templates.GetAsync(actor, id, version, cancellationToken));

    [HttpPost]
    [ProducesResponseType<VacancyTemplateDetail>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Create(VacancyTemplateDraft request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await templates.CreateAsync(actor, request, cancellationToken);
        return result is Result<VacancyTemplateDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value)
            : this.ToHttpResult(result);
    }

    [HttpPatch("{id:guid}")]
    [ProducesResponseType<VacancyTemplateDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Update(Guid id, UpdateVacancyTemplateRequest request, CancellationToken cancellationToken) =>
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
