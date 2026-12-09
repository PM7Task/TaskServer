using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Offers;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;

namespace SmartHire.Api.Offers;

[ApiController]
[Authorize]
[Route("api/v1/offers")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class OffersController(IOffers offers) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<StaffOfferDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] Guid? applicationId = null, [FromQuery] OfferStatus? status = null, [FromQuery] string? sort = null) =>
        sort is null or "-updatedAt" or "updatedAt"
            ? ForActorAsync(actor => offers.ListAsync(actor, new OfferQuery(new PageRequest { Page = page, PageSize = pageSize },
                applicationId, status, sort == "updatedAt"), cancellationToken))
            : Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role == UserRole.Candidate
            ? ToHttp(await offers.GetCandidateAsync(actor, id, cancellationToken))
            : ToHttp(await offers.GetAsync(actor, id, cancellationToken));
    }

    [HttpGet("/api/v1/me/offers")]
    [ProducesResponseType<PagedResult<CandidateOfferDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> MyOffers(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] Guid? applicationId = null, [FromQuery] OfferStatus? status = null, [FromQuery] string? sort = null) =>
        sort is null or "-updatedAt" or "updatedAt"
            ? ForActorAsync(actor => offers.ListCandidateAsync(actor, new OfferQuery(new PageRequest { Page = page, PageSize = pageSize },
                applicationId, status, sort == "updatedAt"), cancellationToken))
            : Task.FromResult<IActionResult>(ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort"));

    [HttpGet("{id:guid}/versions")]
    [ProducesResponseType<PagedResult<OfferRevisionDetail>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Versions(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => offers.ReadVersionsAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    [HttpPost]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Create(CreateOfferRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? key,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await offers.CreateAsync(actor, request, key!.Value, cancellationToken);
        return result is Result<StaffOfferDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value) : ToHttp(result);
    }

    [HttpPatch("{id:guid}")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Update(Guid id, UpdateOfferRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.UpdateAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Submit(Guid id, OfferApprovalRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.SubmitAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/approve")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Approve(Guid id, OfferApprovalRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.ApproveAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/reject-approval")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> RejectApproval(Guid id, RejectOfferApprovalRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.RejectApprovalAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/send")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Send(Guid id, OfferApprovalRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.SendAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/revise")]
    [RequestSizeLimit(64 * 1024)]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> Revise(Guid id, UpdateOfferRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.ReviseAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/withdraw")]
    [ProducesResponseType<StaffOfferDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Withdraw(Guid id, WithdrawOfferRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => offers.WithdrawAsync(actor, id, request, cancellationToken));

    [HttpPost("{id:guid}/respond")]
    [ProducesResponseType<OfferResponseReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Respond(Guid id, OfferResponseRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? key,
        CancellationToken cancellationToken) => ForActorAsync(actor => offers.RespondAsync(actor, id, request, key!.Value, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await run(actor));
    }

    private ObjectResult ToHttp<T>(Result<T> result) =>
        result is Result<T>.Failure { Code: "invalid_transition" or "offer_exists" or "idempotency_conflict" } failure
            ? ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, failure.Code)
            : this.ToHttpResult(result);
}
