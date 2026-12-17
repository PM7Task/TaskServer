using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Onboarding;
using SmartHire.Domain.Onboarding;

namespace SmartHire.Api.Onboarding;

[ApiController]
[Authorize]
[Route("api/v1/onboardings")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class OnboardingsController(IOnboardings onboardings) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<StaffOnboarding>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List([FromQuery] OnboardingListQuery query, CancellationToken cancellationToken) =>
        ReadPageAsync(query, (actor, page) => onboardings.ListAsync(actor, page, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<StaffOnboarding>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken) =>
        JwtAccessTokens.GetActor(User) is { } actor ? this.ToHttpResult(await onboardings.GetAsync(actor, id, cancellationToken)) : Unauthorized();

    [HttpPatch("{id:guid}")]
    [RequestSizeLimit(16 * 1024)]
    [ProducesResponseType<StaffOnboarding>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Update(Guid id, UpdateOnboardingRequest request, CancellationToken cancellationToken) =>
        WriteAsync(actor => onboardings.UpdateAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/no-show")]
    [RequestSizeLimit(8 * 1024)]
    [ProducesResponseType<StaffOnboarding>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> NoShow(Guid id, OnboardingNoShowRequest request, CancellationToken cancellationToken) =>
        WriteAsync(actor => onboardings.NoShowAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/start")]
    [RequestSizeLimit(1024)]
    [ProducesResponseType<StaffOnboarding>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Start(Guid id, ConfirmOnboardingStartRequest request, CancellationToken cancellationToken) =>
        WriteAsync(actor => onboardings.StartAsync(actor, id, request, cancellationToken));

    [HttpGet("/api/v1/me/onboarding")]
    [ProducesResponseType<PagedResult<CandidateOnboarding>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Mine([FromQuery] OnboardingListQuery query, CancellationToken cancellationToken) =>
        ReadPageAsync(query, (actor, page) => onboardings.MineAsync(actor, page, cancellationToken));

    private async Task<IActionResult> WriteAsync(Func<SessionActor, Task<Result<StaffOnboarding>>> write)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        var result = await write(actor);
        return result is Result<StaffOnboarding>.Failure { Code: "invalid_transition" }
            ? ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, "invalid_transition")
            : this.ToHttpResult(result);
    }

    private async Task<IActionResult> ReadPageAsync<T>(OnboardingListQuery query,
        Func<SessionActor, OnboardingQuery, Task<Result<PagedResult<T>>>> read)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        if (query.Sort is not (null or "startDate" or "-startDate"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        return this.ToHttpResult(await read(actor, new(new PageRequest { Page = query.Page, PageSize = query.PageSize },
            query.Status, query.Search, query.Sort != "-startDate")));
    }
}

public sealed class OnboardingListQuery
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = PageRequest.DefaultPage;

    [Range(1, PageRequest.MaxPageSize)]
    public int PageSize { get; init; } = PageRequest.DefaultPageSize;

    [StringLength(128), RegularExpression(@"[^\x00]*")]
    public string? Search { get; init; }

    public OnboardingStatus? Status { get; init; }
    public string? Sort { get; init; }
}
