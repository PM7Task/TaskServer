using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;

namespace SmartHire.Api.Communications;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class ApplicationMessagesController(IApplicationMessages messages) : ControllerBase
{
    [HttpGet("applications/{id:guid}/messages")]
    [ProducesResponseType<PagedResult<ApplicationMessage>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> List(Guid id, [FromQuery] CommunicationListQuery query, CancellationToken cancellationToken) =>
        PageAsync(query, (actor, page) => messages.ListAsync(actor, id, page, cancellationToken));

    [HttpGet("me/messages")]
    [ProducesResponseType<PagedResult<ApplicationMessage>>(StatusCodes.Status200OK)]
    public Task<IActionResult> Mine([FromQuery] CommunicationListQuery query, CancellationToken cancellationToken) =>
        PageAsync(query, (actor, page) => messages.MineAsync(actor, page, cancellationToken));

    [HttpPost("applications/{id:guid}/messages")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<ApplicationMessage>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public Task<IActionResult> Send(Guid id, SendApplicationMessageRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => messages.SendAsync(actor, id, request, cancellationToken), created: true);

    [HttpPost("messages/{id:guid}/reply")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<ApplicationMessage>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Reply(Guid id, ReplyToMessageRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => messages.ReplyAsync(actor, id, request, cancellationToken), created: true);

    [HttpGet("messages/{id:guid}/delivery")]
    [ProducesResponseType<ApplicationMessageDelivery>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Delivery(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => messages.GetDeliveryAsync(actor, id, cancellationToken));

    [HttpPost("messages/{id:guid}/follow-up")]
    [RequestSizeLimit(4 * 1024)]
    [ProducesResponseType<MessageFollowUp>(StatusCodes.Status200OK)]
    [ProducesResponseType<MessageFollowUp>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> FollowUp(Guid id, SaveMessageFollowUpRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => messages.SaveFollowUpAsync(actor, id, request, cancellationToken), created: !request.Version.HasValue);

    [HttpGet("messages/{id:guid}/follow-up")]
    [ProducesResponseType<MessageFollowUp>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetFollowUp(Guid id, CancellationToken cancellationToken) =>
        ForActorAsync(actor => messages.GetFollowUpAsync(actor, id, cancellationToken));

    private Task<IActionResult> PageAsync(CommunicationListQuery query,
        Func<SessionActor, CommunicationQuery, Task<Result<PagedResult<ApplicationMessage>>>> run) =>
        query.Sort is null or "createdAt" or "-createdAt"
            ? ForActorAsync(actor => run(actor, new(new PageRequest { Page = query.Page, PageSize = query.PageSize },
                query.Search, query.Sort == "createdAt")))
            : Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, bool created = false)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return Unauthorized();
        }

        var result = await run(actor);
        if (result is Result<T>.Failure { Code: "email_unavailable" } unavailable)
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status503ServiceUnavailable, unavailable.Code);
        }

        if (result is Result<T>.Failure { Code: "candidate_account_required" or "candidate_email_unavailable" or "invalid_message_direction" or "follow_up_completed" } failure)
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, failure.Code);
        }

        return this.ToHttpResult(result, created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
    }
}

public sealed class CommunicationListQuery
{
    [Range(1, int.MaxValue)]
    public int Page { get; init; } = PageRequest.DefaultPage;

    [Range(1, PageRequest.MaxPageSize)]
    public int PageSize { get; init; } = PageRequest.DefaultPageSize;

    [StringLength(128), RegularExpression(@"[^\x00]*")]
    public string? Search { get; init; }

    public string? Sort { get; init; }
}
