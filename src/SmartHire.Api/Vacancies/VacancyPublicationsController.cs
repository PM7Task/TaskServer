using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;

namespace SmartHire.Api.Vacancies;

[ApiController]
[Authorize]
[Route("api/v1/vacancies/{id:guid}/publications")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class VacancyPublicationsController(IVacancyPublications publications) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<VacancyPublicationSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => publications.ListAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpPost]
    [ProducesResponseType<VacancyPublicationSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Create(Guid id, CreateVacancyPublicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => publications.CreateAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created);

    [HttpPatch("{publicationId:guid}")]
    [ProducesResponseType<VacancyPublicationSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Revise(Guid id, Guid publicationId, ReviseVacancyPublicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => publications.ReviseAsync(actor, id, publicationId, request, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, int successStatus = StatusCodes.Status200OK)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        if (result is Result<T>.Success success)
        {
            return StatusCode(successStatus, success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "forbidden" => StatusCodes.Status403Forbidden,
            "publication_exists" or "version_conflict" or "invalid_transition" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
