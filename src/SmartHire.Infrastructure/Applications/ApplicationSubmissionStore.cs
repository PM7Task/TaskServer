using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Applications;

internal static class ApplicationSubmissionStore
{
    public static DateTimeOffset SubmissionTime(this TimeProvider clock)
    {
        var ticks = clock.GetUtcNow().UtcTicks;
        return new DateTimeOffset(ticks - ticks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
    }

    public static async Task<StoredApplicationSubmission?> FindSubmissionAsync(this SmartHireDbContext database, Guid organizationId, Guid actorId,
        Guid key, DateTimeOffset now, CancellationToken cancellationToken, ApplicationSubmissionRoute route = ApplicationSubmissionRoute.Apply)
    {
        var entries = database.Set<StoredApplicationSubmission>().Where(row => row.OrganizationId == organizationId);
        await entries.Where(row => row.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        return await entries.AsNoTracking().Include(row => row.Application).Where(row => row.ActorId == actorId && row.Route == route && row.Key == key)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public static Task<bool> HasActiveApplicationAsync(this SmartHireDbContext database, Guid organizationId, Guid candidateId, Guid vacancyId,
        CancellationToken cancellationToken) => database.Set<CandidateApplication>().ActiveApplications()
            .AnyAsync(row => row.OrganizationId == organizationId && row.CandidateId == candidateId && row.VacancyId == vacancyId, cancellationToken);

    public static IQueryable<CandidateApplication> ActiveApplications(this IQueryable<CandidateApplication> rows) =>
        rows.Where(row => row.StatusReason != CandidateApplication.TransferredReason && row.CanonicalStage != ApplicationStage.Withdrawn
            && row.CanonicalStage != ApplicationStage.Hired && row.CanonicalStage != ApplicationStage.Rejected);

    public static Task<bool> IsValidPublicationAsync(this SmartHireDbContext database, Vacancy vacancy, Guid? publicationId,
        CancellationToken cancellationToken) => publicationId is null ? Task.FromResult(true) : database.Set<VacancyPublication>()
            .AnyAsync(row => row.Id == publicationId && row.OrganizationId == vacancy.OrganizationId && row.VacancyId == vacancy.Id
                && row.EndedAt == null, cancellationToken);

    public static bool MatchesSubmission(this StoredApplicationSubmission existing, ApplyForVacancyRequest request, Guid candidateId) =>
        existing.Application.VacancyId == request.VacancyId && existing.Application.PublicationId == request.PublicationId
        && existing.CandidateId == candidateId;

    public static Task<PipelineEntry?> FindPipelineEntryAsync(this SmartHireDbContext database, Vacancy vacancy, CancellationToken cancellationToken) =>
        (from assignment in database.Set<VacancyPipeline>().AsNoTracking()
         join stage in database.Set<StoredPipelineStage>().AsNoTracking()
             on new { assignment.OrganizationId, assignment.TemplateId, Version = assignment.TemplateVersion }
             equals new { stage.OrganizationId, stage.TemplateId, stage.Version }
         where assignment.OrganizationId == vacancy.OrganizationId && assignment.VacancyId == vacancy.Id && stage.Position == 0
         select new PipelineEntry(assignment.TemplateId, assignment.TemplateVersion, stage.StageId, stage.SlaHours, stage.AssigneeRole))
            .SingleOrDefaultAsync(cancellationToken);

    public static async Task<CandidateApplication> AddSubmissionAsync(this SmartHireDbContext database, Vacancy vacancy, Guid candidateId, Guid actorId,
        Guid? publicationId, Guid key, DateTimeOffset now, CancellationToken cancellationToken, ApplicationSubmissionRoute route = ApplicationSubmissionRoute.Apply)
    {
        var entry = await database.FindPipelineEntryAsync(vacancy, cancellationToken);
        var created = new CandidateApplication(Guid.NewGuid(), vacancy.Id, vacancy.OrganizationId, candidateId, vacancy.Title, publicationId, now, entry);
        database.Add(created);
        database.Add(new StoredApplicationSubmission(vacancy.OrganizationId, actorId, route, candidateId, key, created.Id, now.AddHours(24)));
        database.AddApplicationEvent(created, ApplicationOutboxEvent.Submitted);
        return created;
    }

    public static void AddApplicationEvent(this SmartHireDbContext database, CandidateApplication row, ApplicationOutboxEvent @event,
        string? transitionReason = null)
    {
        database.Add(new StoredApplicationEvent(row.Id, row.Version, row.StageId, row.CanonicalStage, row.StatusReason, row.UpdatedAt, transitionReason));
        database.Add(new ApplicationOutboxMessage(Guid.NewGuid(), row.OrganizationId, row.Id, row.Version, row.CandidateId, @event,
            row.CanonicalStage, row.UpdatedAt));
    }
}
