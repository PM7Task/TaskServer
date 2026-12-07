using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Identity;

namespace SmartHire.Api.Interviews;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class InterviewsController(IInterviews interviews, IInterviewSlots slots, IInterviewLifecycle lifecycle, IInterviewPlans plans) : ControllerBase
{
    [HttpPost("interviews")]
    [ProducesResponseType<StaffInterviewDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Schedule(ScheduleInterviewRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await interviews.ScheduleAsync(actor, request, cancellationToken);
        return result is Result<StaffInterviewDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Id }, success.Value)
            : ToHttp(result);
    }

    [HttpGet("interviews/{id:guid}")]
    [ProducesResponseType<InterviewDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role is UserRole.Hr or UserRole.HiringManager
            ? ToHttp(await interviews.GetStaffDetailAsync(actor, id, cancellationToken))
            : ToHttp(await interviews.GetAsync(actor, id, cancellationToken));
    }

    [HttpPatch("interviews/{id:guid}")]
    [RequestSizeLimit(256 * 1024)]
    [ProducesResponseType<StaffInterviewPlan>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> UpdatePlan(Guid id, UpdateInterviewPlanRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await plans.UpdateAsync(actor, id, request, cancellationToken));
    }

    [HttpGet("interviews/{id:guid}/plan")]
    [ProducesResponseType<InterviewerPlan>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Plan(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role is UserRole.Hr or UserRole.HiringManager
            ? ToHttp(await plans.GetStaffAsync(actor, id, cancellationToken))
            : ToHttp(await plans.GetInterviewerAsync(actor, id, cancellationToken));
    }

    [HttpGet("interviews")]
    [ProducesResponseType<PagedResult<InterviewDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null) =>
        ListAsync(new PageRequest { Page = page, PageSize = pageSize }, from, to, candidateView: false, cancellationToken);

    [HttpGet("me/interviews")]
    [ProducesResponseType<PagedResult<InterviewDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> MyInterviews(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] DateTimeOffset? from = null, [FromQuery] DateTimeOffset? to = null) =>
        ListAsync(new PageRequest { Page = page, PageSize = pageSize }, from, to, candidateView: true, cancellationToken);

    [HttpGet("interviews/{id:guid}/slots")]
    [ProducesResponseType<PagedResult<InterviewSlotDetail>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListSlots(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await slots.ListAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize },
            cancellationToken));
    }

    [HttpPost("interviews/{id:guid}/slots")]
    [ProducesResponseType<InterviewSlotDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> PublishSlot(Guid id, PublishInterviewSlotRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await slots.PublishAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created);
    }

    [HttpPost("interviews/{id:guid}/book")]
    [ProducesResponseType<InterviewBookingReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Book(Guid id, BookInterviewRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? key,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await slots.BookAsync(actor, id, request, key!.Value, cancellationToken));
    }

    [HttpPost("interviews/{id:guid}/confirm")]
    [ProducesResponseType<InterviewLifecycleReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Confirm(Guid id, ConfirmInterviewRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(actor => lifecycle.ConfirmAsync(actor, id, request, cancellationToken));

    [HttpPost("interviews/{id:guid}/cancel")]
    [ProducesResponseType<InterviewLifecycleReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Cancel(Guid id, CancelInterviewRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(actor => lifecycle.CancelAsync(actor, id, request, cancellationToken));

    [HttpPost("interviews/{id:guid}/reschedule")]
    [ProducesResponseType<InterviewLifecycleReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Reschedule(Guid id, RescheduleInterviewRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(actor => lifecycle.RescheduleAsync(actor, id, request, cancellationToken));

    [HttpPost("interviews/{id:guid}/complete")]
    [ProducesResponseType<InterviewLifecycleReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Complete(Guid id, CompleteInterviewRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(actor => lifecycle.CompleteAsync(actor, id, request, cancellationToken));

    [HttpPost("interviews/{id:guid}/no-show")]
    [ProducesResponseType<InterviewLifecycleReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> NoShow(Guid id, InterviewNoShowRequest request, CancellationToken cancellationToken) =>
        ApplyAsync(actor => lifecycle.NoShowAsync(actor, id, request, cancellationToken));

    private async Task<IActionResult> ApplyAsync(Func<SessionActor, Task<Result<InterviewLifecycleReceipt>>> apply)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await apply(actor));
    }

    private async Task<IActionResult> ListAsync(PageRequest page, DateTimeOffset? from, DateTimeOffset? to, bool candidateView,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized()
            : ToHttp(await interviews.ListAsync(actor, new InterviewQuery(page, from, to), candidateView, cancellationToken));
    }

    private ObjectResult ToHttp<T>(Result<T> result, int successStatus = StatusCodes.Status200OK)
    {
        if (result is Result<T>.Success success)
        {
            return StatusCode(successStatus, success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "forbidden" => StatusCodes.Status403Forbidden,
            "not_found" => StatusCodes.Status404NotFound,
            "schedule_conflict" or "invalid_transition" or "slot_taken" or "slot_exists" or "idempotency_conflict" or "version_conflict" =>
                StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
