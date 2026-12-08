using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Assessments;
using SmartHire.Application.Common;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Identity;

namespace SmartHire.Api.Assessments;

[ApiController]
[Authorize]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class AssessmentsController(IAssessments assessments, ICandidateComparison comparison) : ControllerBase
{
    [HttpGet("vacancies/{id:guid}/candidate-comparison")]
    [ProducesResponseType<CandidateComparisonPage>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CompareCandidates(Guid id,
        [FromQuery, BindRequired] Guid templateId, [FromQuery, BindRequired, Range(1, int.MaxValue)] int templateVersion, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        if (sort is not (null or "name" or "-name"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        var query = new CandidateComparisonQuery(templateId, templateVersion, new PageRequest { Page = page, PageSize = pageSize },
            search, sort == "-name");
        return this.ToHttpResult(await comparison.ReadAsync(actor, id, query, cancellationToken));
    }

    [HttpGet("assessments")]
    [ProducesResponseType<PagedResult<AssessmentSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] Guid? applicationId = null, [FromQuery] AssessmentStatus? status = null,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null) =>
        ListAsync(new PageRequest { Page = page, PageSize = pageSize }, applicationId, status, search, sort, candidateView: false, cancellationToken);

    [HttpGet("me/assessments")]
    [ProducesResponseType<PagedResult<AssessmentSummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> MyAssessments(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery] Guid? applicationId = null, [FromQuery] AssessmentStatus? status = null,
        [FromQuery, StringLength(128), RegularExpression(@"[^\x00]*")] string? search = null, [FromQuery] string? sort = null) =>
        ListAsync(new PageRequest { Page = page, PageSize = pageSize }, applicationId, status, search, sort, candidateView: true, cancellationToken);

    [HttpGet("assessments/{id:guid}")]
    [ProducesResponseType<CandidateAssessmentDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        return actor.Role == UserRole.Candidate
            ? this.ToHttpResult(await assessments.GetCandidateAsync(actor, id, cancellationToken))
            : this.ToHttpResult(await assessments.GetStaffAsync(actor, id, cancellationToken));
    }

    [HttpPost("assessments")]
    [ProducesResponseType<StaffAssessmentDetail>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Assign(AssignAssessmentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await assessments.AssignAsync(actor, request, cancellationToken);
        return result is Result<StaffAssessmentDetail>.Success success
            ? CreatedAtAction(nameof(Detail), new { success.Value.Assessment.Id }, success.Value) : ToHttp(result);
    }

    [HttpPost("assessments/{id:guid}/cancel")]
    [ProducesResponseType<AssessmentSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Cancel(Guid id, CancelAssessmentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await assessments.CancelAsync(actor, id, request, cancellationToken));
    }

    [HttpPost("assessments/{id:guid}/submit")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [ProducesResponseType<AssessmentSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Submit(Guid id, SubmitAssessmentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await assessments.SubmitAsync(actor, id, request, cancellationToken));
    }

    [HttpPost("assessments/{id:guid}/review")]
    [RequestSizeLimit(32 * 1024)]
    [ProducesResponseType<StaffAssessmentDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge)]
    public async Task<IActionResult> Review(Guid id, ReviewAssessmentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToHttp(await assessments.ReviewAsync(actor, id, request, cancellationToken));
    }

    private async Task<IActionResult> ListAsync(PageRequest page, Guid? applicationId, AssessmentStatus? status, string? search, string? sort,
        bool candidateView, CancellationToken cancellationToken)
    {
        if (sort is not (null or "dueAt" or "-dueAt"))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await assessments.ListAsync(actor,
            new AssessmentQuery(page, applicationId, status, search, sort == "-dueAt"), candidateView, cancellationToken));
    }

    private ObjectResult ToHttp<T>(Result<T> result) =>
        result is Result<T>.Failure { Code: "invalid_transition" or "assessment_exists" } failure
            ? ApiProblemDetails.ForCode(this, StatusCodes.Status409Conflict, failure.Code)
            : this.ToHttpResult(result);
}
