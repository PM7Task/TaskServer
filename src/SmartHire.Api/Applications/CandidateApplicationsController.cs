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
using SmartHire.Domain.Identity;

namespace SmartHire.Api.Applications;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class CandidateApplicationsController(ICandidateApplications applications, IStaffApplications staffApplications,
    IStaffApplicationIntake intake, IApplicationTransfers transfers, IApplicationTransitions transitions, IApplicationDecisions decisions,
    IStageAssignments stageAssignments) : ControllerBase
{
    [HttpPost("applications")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Apply(ApplyForVacancyRequest request, [FromHeader(Name = "Idempotency-Key"), Required] Guid? key,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role == UserRole.Candidate
            ? ToHttpResult(await applications.ApplyAsync(actor, request, key!.Value, cancellationToken), created: true)
            : ToHttpResult(await intake.ApplyAsync(actor, request, key!.Value, cancellationToken), created: true);
    }

    [HttpPost("candidates")]
    [ProducesResponseType<RecruitingCandidateReceipt>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> CreateCandidate(CreateRecruitingCandidateRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => intake.CreateCandidateAsync(actor, request, cancellationToken), created: true);

    [HttpPost("candidates/import")]
    [RequestSizeLimit(512 * 1024)]
    [ProducesResponseType<RecruitingCandidateImportResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> ImportCandidates(ImportRecruitingCandidatesRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => intake.ImportAsync(actor, request, cancellationToken));

    [HttpGet("me/applications")]
    [ProducesResponseType<PagedResult<CandidateApplicationDetail>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] string? stage = null, [FromQuery] string? sort = null)
    {
        if (ListFilterError(stage, sort, out var canonicalStage) is { } error)
        {
            return Task.FromResult<IActionResult>(error);
        }

        var query = new CandidateApplicationQuery(new PageRequest { Page = page, PageSize = pageSize }, canonicalStage, search?.Trim(),
            sort == "updatedAt");
        return ForActorAsync(actor => applications.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("applications")]
    [ProducesResponseType<PagedResult<StaffApplicationDetail>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> StaffList(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null,
        [FromQuery] Guid? vacancyId = null, [FromQuery] string? stage = null, [FromQuery] string? sort = null, [FromQuery] bool shortlisted = false)
    {
        if (ListFilterError(stage, sort, out var canonicalStage) is { } error)
        {
            return Task.FromResult<IActionResult>(error);
        }

        var query = new StaffApplicationQuery(new PageRequest { Page = page, PageSize = pageSize }, vacancyId, canonicalStage, search?.Trim(),
            sort == "updatedAt", shortlisted);
        return ForActorAsync(actor => staffApplications.ListAsync(actor, query, cancellationToken));
    }

    [HttpGet("applications/{id:guid}")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role == UserRole.Candidate
            ? ToHttpResult(await applications.GetAsync(actor, id, cancellationToken))
            : ToHttpResult(await staffApplications.GetAsync(actor, id, cancellationToken));
    }

    [HttpGet("applications/{id:guid}/timeline")]
    [ProducesResponseType<PagedResult<CandidateApplicationEvent>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> Timeline(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var paging = new PageRequest { Page = page, PageSize = pageSize };
        return ForActorAsync(actor => actor.Role == UserRole.Candidate
            ? applications.TimelineAsync(actor, id, paging, cancellationToken)
            : staffApplications.TimelineAsync(actor, id, paging, cancellationToken));
    }

    [HttpPost("applications/{id:guid}/withdraw")]
    [ProducesResponseType<CandidateApplicationDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Withdraw(Guid id, WithdrawApplicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => applications.WithdrawAsync(actor, id, request, cancellationToken));

    [HttpPost("applications/{id:guid}/transfer")]
    [ProducesResponseType<ApplicationTransferReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Transfer(Guid id, TransferApplicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => transfers.TransferAsync(actor, id, request, cancellationToken));

    [HttpPost("applications/{id:guid}/transition")]
    [ProducesResponseType<ApplicationTransitionReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Transition(Guid id, TransitionApplicationRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => transitions.TransitionAsync(actor, id, request, cancellationToken));

    [HttpPost("applications/bulk-transition")]
    [RequestSizeLimit(256 * 1024)]
    [ProducesResponseType<BulkApplicationTransitionReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public Task<IActionResult> BulkTransition(BulkApplicationTransitionRequest request,
        [FromHeader(Name = "Idempotency-Key"), Required] Guid? key, CancellationToken cancellationToken) =>
        ForActorAsync(actor => transitions.BulkTransitionAsync(actor, request, key!.Value, cancellationToken));

    [HttpPost("applications/{id:guid}/decision")]
    [ProducesResponseType<ApplicationDecisionReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> Decide(Guid id, ApplicationDecisionRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => decisions.DecideAsync(actor, id, request, cancellationToken));

    [HttpPatch("applications/{id:guid}/stage-assignee")]
    [ProducesResponseType<StageAssignmentReceipt>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> AssignStage(Guid id, AssignApplicationStageRequest request, CancellationToken cancellationToken) =>
        ForActorAsync(actor => stageAssignments.AssignAsync(actor, id, request, cancellationToken));

    [HttpGet("applications/{id:guid}/stage-assignee")]
    [ProducesResponseType<PagedResult<StageAssignmentEvent>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public Task<IActionResult> StageAssignmentsHistory(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ForActorAsync(actor => stageAssignments.HistoryAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));

    private async Task<IActionResult> ForActorAsync<T>(Func<SessionActor, Task<Result<T>>> run, bool created = false)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttpResult(await run(actor), created);
    }

    private IActionResult ToHttpResult<T>(Result<T> result, bool created = false)
    {
        if (result is Result<T>.Success success)
        {
            return created ? success.Value switch
            {
                CandidateApplicationDetail application => CreatedAtAction(nameof(Detail), new { application.Id }, application),
                StaffApplicationDetail application => CreatedAtAction(nameof(Detail), new { application.Id }, application),
                _ => StatusCode(StatusCodes.Status201Created, success.Value)
            } : Ok(success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "forbidden" => StatusCodes.Status403Forbidden,
            "not_found" => StatusCodes.Status404NotFound,
            "idempotency_conflict" or "application_exists" or "candidate_exists" or "candidate_merged" or "version_conflict"
                or "invalid_transition" or "vacancy_not_open" or "already_shortlisted" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }

    private ObjectResult? ListFilterError(string? stage, string? sort, out ApplicationStage? canonicalStage)
    {
        if (!VacancyQueryParameters.TryParse<ApplicationStage>(stage, out canonicalStage))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_stage");
        }

        return sort is null or "-updatedAt" or "updatedAt" ? null
            : ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
    }
}
