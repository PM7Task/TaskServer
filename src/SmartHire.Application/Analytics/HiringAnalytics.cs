using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Analytics;

public sealed record AnalyticsFilter(DateTimeOffset From, DateTimeOffset To, Guid? DepartmentId, Guid? VacancyId, Guid? SourceId);

public sealed record AnalyticsOverview(AnalyticsFilter Filter, long Applications, long Hired, long Rejected, long Withdrawn, decimal? HireRate);

public sealed record AnalyticsStage(ApplicationStage Stage, long Reached, long? PreviousReached, decimal? ConversionFromPrevious);

public sealed record AnalyticsFunnel(AnalyticsFilter Filter, long Applications, IReadOnlyList<AnalyticsStage> Stages, long Rejected, long Withdrawn);

public interface IHiringAnalytics
{
    Task<Result<AnalyticsFunnel>> ReadFunnelAsync(SessionActor actor, AnalyticsFilter filter, CancellationToken cancellationToken);
}
