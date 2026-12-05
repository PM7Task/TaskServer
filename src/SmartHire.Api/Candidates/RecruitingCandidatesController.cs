using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Api.Vacancies;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Api.Candidates;

[ApiController]
[Authorize]
[Route("api/v1/candidates")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class RecruitingCandidatesController(IRecruitingCandidates candidates) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<RecruitingCandidateCard>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] Guid? vacancyId = null, [FromQuery] string? stage = null, [FromQuery] string? origin = null,
        [FromQuery] string? sort = null)
    {
        if (!VacancyQueryParameters.TryParse<ApplicationStage>(stage, out var canonicalStage))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_stage"));
        }

        if (!VacancyQueryParameters.TryParse<CandidateOrigin>(origin, out var candidateOrigin))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_origin"));
        }

        CandidateSort? order = sort switch
        {
            null or "-createdAt" => CandidateSort.Recent,
            "createdAt" => CandidateSort.Oldest,
            "name" => CandidateSort.Name,
            "-name" => CandidateSort.NameDescending,
            _ => null
        };
        if (order is null)
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        var query = new RecruitingCandidateQuery(new PageRequest { Page = page, PageSize = pageSize }, search?.Trim(), vacancyId,
            canonicalStage, candidateOrigin, order.Value);
        return ForActorAsync(actor => candidates.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<RecruitingCandidateCard>(StatusCodes.Status200OK)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => candidates.GetAsync(actor, id, cancellationToken));

    [HttpGet("{id:guid}/timeline")]
    [ProducesResponseType<PagedResult<RecruitingCandidateTimelineEntry>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Timeline(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => candidates.TimelineAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await run(actor));
    }
}
