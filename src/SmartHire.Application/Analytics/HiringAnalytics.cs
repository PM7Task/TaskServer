using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Analytics;

public sealed record AnalyticsFilter(DateTimeOffset From, DateTimeOffset To, Guid? DepartmentId, Guid? VacancyId, Guid? SourceId);

public sealed record AnalyticsOverview(AnalyticsFilter Filter, long Applications, long Hired, long Rejected, long Withdrawn, decimal? HireRate);

public sealed record AnalyticsStage(ApplicationStage Stage, long Reached, long? PreviousReached, decimal? ConversionFromPrevious);

public sealed record AnalyticsFunnel(AnalyticsFilter Filter, long Applications, IReadOnlyList<AnalyticsStage> Stages, long Rejected, long Withdrawn);

public sealed record AnalyticsSourceCost(string Currency, decimal CostMinor, long Applications, long Hired,
    decimal CostPerApplicationMinor, decimal? CostPerHireMinor);

public sealed record AnalyticsSource(Guid? SourceId, string? SourceCode, long Applications, long Hired, decimal HireRate,
    long ApplicationsWithoutCost, long HiresWithoutCost, IReadOnlyList<AnalyticsSourceCost>? Costs);

public sealed record AnalyticsSources(AnalyticsFilter Filter, IReadOnlyList<AnalyticsSource> Sources);

public interface IHiringAnalytics
{
    Task<Result<AnalyticsFunnel>> ReadFunnelAsync(SessionActor actor, AnalyticsFilter filter, CancellationToken cancellationToken);
    Task<Result<AnalyticsSources>> ReadSourcesAsync(SessionActor actor, AnalyticsFilter filter, CancellationToken cancellationToken);
}
