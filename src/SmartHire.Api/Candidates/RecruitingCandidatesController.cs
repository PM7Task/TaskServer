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
public sealed class RecruitingCandidatesController(IRecruitingCandidates candidates, ICandidateClassification classification,
    ICandidateDuplicates duplicates, ICandidateMerge merge) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<RecruitingCandidateCard>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] Guid? vacancyId = null, [FromQuery] string? stage = null, [FromQuery] string? origin = null,
        [FromQuery] string? sort = null, [FromQuery, StringLength(64), RegularExpression(@"[^\x00-\x1F\x7F]*")] string? tag = null,
        [FromQuery] bool? inReserve = null)
    {
        if (!VacancyQueryParameters.TryParse<ApplicationStage>(stage, out var canonicalStage))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_stage"));
        }

        if (!VacancyQueryParameters.TryParse<CandidateOrigin>(origin, out var candidateOrigin))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_origin"));
        }

        if (CandidateQueryParameters.ParseSort(sort) is not CandidateSort order)
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        var query = new RecruitingCandidateQuery(new PageRequest { Page = page, PageSize = pageSize }, search?.Trim(), vacancyId,
            canonicalStage, candidateOrigin, order, tag?.Trim(), inReserve);
        return ForActorAsync(actor => candidates.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<RecruitingCandidateCard>(StatusCodes.Status200OK)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => candidates.GetAsync(actor, id, cancellationToken));

    [HttpGet("duplicates")]
    [ProducesResponseType<PagedResult<CandidateDuplicateHint>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Duplicates([FromQuery, Required] Guid? candidateId, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => duplicates.FindAsync(actor, candidateId!.Value, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpPost("merge")]
    [ProducesResponseType<CandidateMergeReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Merge(MergeCandidatesRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await merge.MergeAsync(actor, request, cancellationToken);
        return result is Result<CandidateMergeReceipt>.Failure { Code: "merge_identity_conflict" or "merge_application_conflict" } conflict
            ? ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, conflict.Code) : this.ToHttpResult(result);
    }

    [HttpGet("{id:guid}/timeline")]
    [ProducesResponseType<PagedResult<RecruitingCandidateTimelineEntry>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Timeline(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => candidates.TimelineAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpPost("{id:guid}/tags")]
    [ProducesResponseType<RecruitingCandidateTag>(StatusCodes.Status200OK)]
    public Task<IActionResult> AddTag(Guid id, AddRecruitingCandidateTagRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => classification.AddTagAsync(actor, id, request, cancellationToken));

    [HttpDelete("{id:guid}/tags/{tagId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> RemoveTag(Guid id, Guid tagId, CancellationToken cancellationToken) =>
        ForActorAsync(actor => classification.RemoveTagAsync(actor, id, tagId, cancellationToken), noContent: true);

    [HttpPost("{id:guid}/reserve")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> EnterReserve(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => classification.SetReserveAsync(actor, id, true, cancellationToken), noContent: true);

    [HttpDelete("{id:guid}/reserve")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public Task<IActionResult> ExitReserve(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => classification.SetReserveAsync(actor, id, false, cancellationToken), noContent: true);

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, bool noContent = false)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        return noContent && result is Result<T>.Success ? NoContent() : this.ToHttpResult(result);
    }
}
