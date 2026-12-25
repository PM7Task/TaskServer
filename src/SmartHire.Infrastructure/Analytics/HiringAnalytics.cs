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
        if (actor.OrganizationId is not Guid organization || actor.MembershipId is null
            || actor.Role is not (UserRole.Admin or UserRole.Hr or UserRole.HiringManager))
        {
            return new Result<AnalyticsFunnel>.Failure("forbidden");
        }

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

        var reach = from history in database.Set<StoredApplicationEvent>()
                    join application in cohort on history.ApplicationId equals application.Id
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
}
