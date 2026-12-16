using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Onboarding;

namespace SmartHire.Api.Onboarding;

[ApiController]
[Authorize]
[Route("api/v1/onboardings/{id:guid}/tasks")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class OnboardingTasksController(IOnboardingChecklist checklist) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<OnboardingTaskDetail>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> List(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        if (sort is not (null or "createdAt" or "-createdAt"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        var result = await checklist.ListAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, search,
            sort == "-createdAt", cancellationToken);
        return this.ToHttpResult(result);
    }

    [HttpPost]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<OnboardingTaskDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Create(Guid id, CreateOnboardingTaskRequest request, CancellationToken cancellationToken) =>
        JwtAccessTokens.GetActor(User) is { } actor
            ? ToHttp(await checklist.CreateAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created) : Unauthorized();

    [HttpPatch("{taskId:guid}")]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<OnboardingTaskDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> SetCompletion(Guid id, Guid taskId, CompleteOnboardingTaskRequest request, CancellationToken cancellationToken) =>
        JwtAccessTokens.GetActor(User) is { } actor
            ? ToHttp(await checklist.SetCompletionAsync(actor, id, taskId, request, cancellationToken), StatusCodes.Status200OK) : Unauthorized();

    [HttpPost("apply-template")]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<OnboardingTemplateResult>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> ApplyTemplate(Guid id, ApplyOnboardingTemplateRequest request, CancellationToken cancellationToken) =>
        JwtAccessTokens.GetActor(User) is { } actor
            ? ToHttp(await checklist.ApplyTemplateAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created) : Unauthorized();

    private ObjectResult ToHttp<T>(Result<T> result, int successStatus) =>
        result is Result<T>.Failure { Code: "invalid_transition" or "template_already_applied" } failure
            ? ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, failure.Code) : this.ToHttpResult(result, successStatus);
}
