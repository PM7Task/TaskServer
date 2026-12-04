using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Vacancies;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Api.Applications;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class CandidateApplicationsController(ICandidateApplications applications) : ControllerBase
{
    [HttpPost("applications")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Apply(ApplyForVacancyRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? key,
        CancellationToken cancellationToken) =>
        ForActorAsync(actor => applications.ApplyAsync(actor, request, key!.Value, cancellationToken), created: true);

    [HttpGet("me/applications")]
    [ProducesResponseType<PagedResult<CandidateApplicationDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] string? stage = null, [FromQuery] string? sort = null)
    {
        if (!VacancyQueryParameters.TryParse<ApplicationStage>(stage, out var canonicalStage))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_stage"));
        }

        if (sort is not (null or "-updatedAt" or "updatedAt"))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        var query = new CandidateApplicationQuery(new PageRequest { Page = page, PageSize = pageSize }, canonicalStage, search?.Trim(),
            sort == "updatedAt");
        return ForActorAsync(actor => applications.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("applications/{id:guid}")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => applications.GetAsync(actor, id, cancellationToken));

    [HttpGet("applications/{id:guid}/timeline")]
    [ProducesResponseType<PagedResult<CandidateApplicationEvent>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Timeline(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => applications.TimelineAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpPost("applications/{id:guid}/withdraw")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Withdraw(Guid id, WithdrawApplicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => applications.WithdrawAsync(actor, id, request, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, bool created = false)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        if (result is Result<T>.Success success)
        {
            return created && success.Value is CandidateApplicationDetail application
                ? CreatedAtAction(nameof(Detail), new { application.Id }, application)
                : Ok(success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "forbidden" => StatusCodes.Status403Forbidden,
            "not_found" => StatusCodes.Status404NotFound,
            "idempotency_conflict" or "application_exists" or "version_conflict" or "invalid_transition" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
