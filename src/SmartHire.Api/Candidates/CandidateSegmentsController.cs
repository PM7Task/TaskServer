using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Candidates;

[ApiController]
[Authorize]
[Route("api/v1/candidate-segments")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class CandidateSegmentsController(ICandidateSegments segments) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<CandidateSegmentDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(120), RegularExpression(@"[^\x00]*")] string? search = null) =>
        ForActorAsync(actor => segments.ListAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, search?.Trim(), cancellationToken));

    [HttpPost]
    [ProducesResponseType<CandidateSegmentDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Create(CreateCandidateSegmentRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => segments.CreateAsync(actor, request, cancellationToken), StatusCodes.Status201Created);

    [HttpPatch("{id:guid}")]
    [ProducesResponseType<CandidateSegmentDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Update(Guid id, UpdateCandidateSegmentRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => segments.UpdateAsync(actor, id, request, cancellationToken));

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Delete(Guid id, [FromQuery, Range(1, int.MaxValue)] int version, CancellationToken cancellationToken) =>
        ForActorAsync(actor => segments.DeleteAsync(actor, id, version, cancellationToken), StatusCodes.Status204NoContent);

    [HttpGet("{id:guid}/candidates")]
    [ProducesResponseType<PagedResult<RecruitingCandidateCard>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Candidates(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize, [FromQuery] string? sort = null)
    {
        if (CandidateQueryParameters.ParseSort(sort) is not CandidateSort order)
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        return ForActorAsync(actor => segments.ResultsAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, order, cancellationToken));
    }

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, int status = StatusCodes.Status200OK)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        return status == StatusCodes.Status204NoContent && result is Result<T>.Success ? NoContent() : this.ToHttpResult(result, status);
    }
}
