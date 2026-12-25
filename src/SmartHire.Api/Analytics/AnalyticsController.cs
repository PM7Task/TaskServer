using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Analytics;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Api.Analytics;

[ApiController]
[Authorize]
[Route("api/v1/analytics")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
public sealed class AnalyticsController(IHiringAnalytics analytics) : ControllerBase
{
    [HttpGet("overview")]
    [EndpointDescription("Counts applications created in [from, to) and their recorded outcomes before to. Hire rate is hired / applications, or null for an empty cohort.")]
    [ProducesResponseType<AnalyticsOverview>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Overview([FromQuery] AnalyticsQuery query, CancellationToken cancellationToken)
    {
        var result = await ReadAsync(query, analytics.ReadFunnelAsync, cancellationToken);
        if (result is not Result<AnalyticsFunnel>.Success success)
        {
            return ReportResult(result);
        }

        var report = success.Value;
        var hired = report.Stages.Single(row => row.Stage == ApplicationStage.Hired).Reached;
        return Ok(new AnalyticsOverview(report.Filter, report.Applications, hired, report.Rejected, report.Withdrawn,
            report.Applications == 0 ? null : hired / (decimal)report.Applications));
    }

    [HttpGet("funnel")]
    [EndpointDescription("Counts distinct cohort applications reaching each canonical stage before to. Conversion is reached / previousReached when the previous count is positive.")]
    [ProducesResponseType<AnalyticsFunnel>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Funnel([FromQuery] AnalyticsQuery query, CancellationToken cancellationToken) =>
        ReportResult(await ReadAsync(query, analytics.ReadFunnelAsync, cancellationToken));

    [HttpGet("sources")]
    [EndpointDescription("Groups cohort applications by original publication source. Counts each priced publication once and divides cost by attributed applications or hires in its currency.")]
    [ProducesResponseType<AnalyticsSources>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Sources([FromQuery] AnalyticsQuery query, CancellationToken cancellationToken) =>
        ReportResult(await ReadAsync(query, analytics.ReadSourcesAsync, cancellationToken));

    private IActionResult ReportResult<T>(Result<T> result) =>
        result is Result<T>.Failure { Code: "unauthenticated" } ? Unauthorized() : this.ToHttpResult(result);

    private async Task<Result<T>> ReadAsync<T>(AnalyticsQuery query,
        Func<SessionActor, AnalyticsFilter, CancellationToken, Task<Result<T>>> read, CancellationToken cancellationToken)
    {
        if (JwtAccessTokens.GetActor(User) is not { } actor)
        {
            return new Result<T>.Failure("unauthenticated");
        }

        if (!DateTimeOffset.TryParseExact(query.From, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var from)
            || !DateTimeOffset.TryParseExact(query.To, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var to)
            || from >= to || query.DepartmentId == Guid.Empty || query.VacancyId == Guid.Empty || query.SourceId == Guid.Empty)
        {
            return new Result<T>.Failure("invalid_input");
        }

        return await read(actor, new(from, to, query.DepartmentId, query.VacancyId, query.SourceId), cancellationToken);
    }
}

public sealed class AnalyticsQuery
{
    [FromQuery(Name = "from"), BindRequired, Required]
    public required string From { get; init; }

    [FromQuery(Name = "to"), BindRequired, Required]
    public required string To { get; init; }

    [FromQuery(Name = "departmentId")]
    public Guid? DepartmentId { get; init; }

    [FromQuery(Name = "vacancyId")]
    public Guid? VacancyId { get; init; }

    [FromQuery(Name = "sourceId")]
    public Guid? SourceId { get; init; }
}
