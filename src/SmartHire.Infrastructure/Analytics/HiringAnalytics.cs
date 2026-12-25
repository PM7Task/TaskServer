using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Analytics;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Analytics;

internal sealed class HiringAnalytics(SmartHireDbContext database) : IHiringAnalytics
{
    private static readonly ApplicationStage[] FunnelStages =
    [
        ApplicationStage.New, ApplicationStage.Screening, ApplicationStage.Interview, ApplicationStage.Assessment,
        ApplicationStage.FinalDecision, ApplicationStage.Offer, ApplicationStage.Hired
    ];

    public async Task<Result<AnalyticsFunnel>> ReadFunnelAsync(SessionActor actor, AnalyticsFilter filter, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<AnalyticsFunnel>.Failure("forbidden");
        }

        var reach = from history in database.Set<StoredApplicationEvent>()
                    join application in ReadCohort(actor, filter) on history.ApplicationId equals application.Id
                    where history.OccurredAt < filter.To
                    select new { history.ApplicationId, history.CanonicalStage };
        var counts = await reach.Distinct().GroupBy(row => row.CanonicalStage)
            .Select(group => new { Stage = group.Key, Count = group.LongCount() })
            .ToDictionaryAsync(row => row.Stage, row => row.Count, cancellationToken);

        long? previous = null;
        var stages = new List<AnalyticsStage>(FunnelStages.Length);
        foreach (var stage in FunnelStages)
        {
            var reached = counts.GetValueOrDefault(stage);
            stages.Add(new(stage, reached, previous, previous is > 0 ? reached / (decimal)previous.Value : null));
            previous = reached;
        }

        return new Result<AnalyticsFunnel>.Success(new(filter, counts.GetValueOrDefault(ApplicationStage.New), stages,
            counts.GetValueOrDefault(ApplicationStage.Rejected), counts.GetValueOrDefault(ApplicationStage.Withdrawn)));
    }

    public async Task<Result<AnalyticsSources>> ReadSourcesAsync(SessionActor actor, AnalyticsFilter filter, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<AnalyticsSources>.Failure("forbidden");
        }

        var hired = database.Set<StoredApplicationEvent>()
            .Where(row => row.CanonicalStage == ApplicationStage.Hired && row.OccurredAt < filter.To);
        var publicationCounts = ReadCohort(actor, filter)
            .GroupBy(row => new { row.OrganizationId, row.VacancyId, row.PublicationId })
            .Select(group => new
            {
                group.Key.OrganizationId,
                group.Key.VacancyId,
                group.Key.PublicationId,
                Applications = group.LongCount(),
                Hired = group.LongCount(row => hired.Any(eventRow => eventRow.ApplicationId == row.Id))
            });
        var rows = await (from counts in publicationCounts
                          join publication in database.Set<VacancyPublication>()
                              on new { counts.OrganizationId, counts.VacancyId, counts.PublicationId }
                              equals new { publication.OrganizationId, publication.VacancyId, PublicationId = (Guid?)publication.Id } into publications
                          from publication in publications.DefaultIfEmpty()
                          select new SourcePublication(publication == null ? null : publication.SourceId,
                              publication == null ? null : publication.Source.Code, publication == null ? null : publication.Currency,
                              publication == null ? null : publication.CostMinor, counts.Applications, counts.Hired)).ToArrayAsync(cancellationToken);

        var sources = rows.GroupBy(row => new { row.SourceId, row.SourceCode })
            .Select(group =>
            {
                var applications = group.Sum(row => row.Applications);
                var hires = group.Sum(row => row.Hired);
                var unpriced = group.Where(row => row.CostMinor is null || row.Currency is null).ToArray();
                var costs = group.Where(row => row.CostMinor.HasValue && row.Currency is not null)
                    .GroupBy(row => row.Currency!, StringComparer.Ordinal)
                    .OrderBy(currency => currency.Key, StringComparer.Ordinal)
                    .Select(CalculateCosts).ToArray();
                return new AnalyticsSource(group.Key.SourceId, group.Key.SourceCode, applications, hires, hires / (decimal)applications,
                    unpriced.Sum(row => row.Applications), unpriced.Sum(row => row.Hired), costs.Length == 0 ? null : costs);
            })
            .OrderBy(row => row.SourceId is null)
            .ThenBy(row => row.SourceCode, StringComparer.Ordinal)
            .ThenBy(row => row.SourceId)
            .ToArray();
        return new Result<AnalyticsSources>.Success(new(filter, sources));
    }

    private static AnalyticsSourceCost CalculateCosts(IGrouping<string, SourcePublication> currency)
    {
        var applications = currency.Sum(row => row.Applications);
        var hires = currency.Sum(row => row.Hired);
        var cost = currency.Sum(row => (decimal)row.CostMinor!.Value);
        return new(currency.Key, cost, applications, hires, cost / applications, hires == 0 ? null : cost / hires);
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr or UserRole.HiringManager;

    private IQueryable<CandidateApplication> ReadCohort(SessionActor actor, AnalyticsFilter filter)
    {
        var organization = actor.OrganizationId!.Value;
        var vacancies = actor.Role == UserRole.Admin
            ? database.Set<Vacancy>().Where(row => row.OrganizationId == organization)
            : database.VacanciesVisibleTo(actor);
        if (actor.Role == UserRole.Admin && actor.DepartmentId.HasValue)
        {
            var scope = database.DepartmentsInScope(organization, actor.DepartmentId);
            vacancies = vacancies.Where(row => scope.Any(department => department.Id == row.DepartmentId));
        }

        if (filter.DepartmentId.HasValue)
        {
            var departments = database.DepartmentsInScope(organization, filter.DepartmentId);
            vacancies = vacancies.Where(row => departments.Any(department => department.Id == row.DepartmentId));
        }

        if (filter.VacancyId.HasValue)
        {
            vacancies = vacancies.Where(row => row.Id == filter.VacancyId);
        }

        var cohort = database.ApplicationsForVacancies(vacancies)
            .Where(row => row.CreatedAt >= filter.From && row.CreatedAt < filter.To);
        if (filter.SourceId.HasValue)
        {
            var publications = database.Set<VacancyPublication>().Where(row => row.OrganizationId == organization && row.SourceId == filter.SourceId);
            cohort = cohort.Where(row => publications.Any(publication => publication.Id == row.PublicationId && publication.VacancyId == row.VacancyId));
        }

        return cohort;
    }

    private sealed record SourcePublication(Guid? SourceId, string? SourceCode, string? Currency, long? CostMinor, long Applications, long Hired);
}
