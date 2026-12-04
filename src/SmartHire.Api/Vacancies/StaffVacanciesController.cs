using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Api.Vacancies;

[ApiController]
[Authorize]
[Route("api/v1/vacancies")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class StaffVacanciesController(IStaffVacancies vacancies) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<StaffVacancySummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] string? status = null, [FromQuery] string? sort = null)
    {
        if (!VacancyQueryParameters.TryParse<VacancyStatus>(status, out var state))
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_status"));
        }

        var order = VacancyQueryParameters.ParseSort(sort);
        if (order is null)
        {
            return Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));
        }

        var query = new StaffVacancyQuery(new PageRequest { Page = page, PageSize = pageSize }, search?.Trim(), state, order.Value);
        return ForActorAsync(actor => vacancies.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => vacancies.GetAsync(actor, id, cancellationToken));

    [HttpPost]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Create(CreateVacancyRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => vacancies.CreateAsync(actor, request, cancellationToken), created: true);

    [HttpPatch("{id:guid}")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Revise(Guid id, ReviseVacancyRequest request, CancellationToken cancellationToken)
    {
        if (request.RecruiterMembershipId is not Guid recruiterId)
        {
            return ForActorAsync(actor => vacancies.ReviseAsync(actor, id, request, cancellationToken));
        }

        return request.HasContentChanges
            ? Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "mixed_recruiter_assignment"))
            : ForActorAsync(actor => vacancies.ReassignRecruiterAsync(actor, id, request.Version, recruiterId, cancellationToken), noContent: true);
    }

    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Submit(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Submit, request.Version, cancellationToken);

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Approve(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Approve, request.Version, cancellationToken);

    [HttpPost("{id:guid}/reject-approval")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> RejectApproval(Guid id, RejectVacancyApprovalRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.RejectApproval, request.Version, cancellationToken, request.Reason);

    [HttpPost("{id:guid}/publish")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Publish(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Publish, request.Version, cancellationToken);

    [HttpPost("{id:guid}/pause")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Pause(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Pause, request.Version, cancellationToken);

    [HttpPost("{id:guid}/reopen")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Reopen(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Reopen, request.Version, cancellationToken);

    [HttpPost("{id:guid}/close")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Close(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Close, request.Version, cancellationToken);

    [HttpPost("{id:guid}/archive")]
    [ProducesResponseType<StaffVacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Archive(Guid id, VacancyVersionRequest request, CancellationToken cancellationToken) =>
        ActAsync(id, VacancyAction.Archive, request.Version, cancellationToken);

    private Task<IActionResult> ActAsync(Guid id, VacancyAction action, int version, CancellationToken cancellationToken, string? reason = null) =>
        ForActorAsync(actor => vacancies.ActAsync(actor, id, action, version, reason, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, bool created = false, bool noContent = false)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        if (result is Result<T>.Success success)
        {
            if (noContent)
            {
                return NoContent();
            }

            return created && success.Value is StaffVacancyDetail vacancy
                ? CreatedAtAction(nameof(Detail), new { vacancy.Id }, vacancy)
                : Ok(success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "forbidden" => StatusCodes.Status403Forbidden,
            "version_conflict" or "invalid_transition" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
