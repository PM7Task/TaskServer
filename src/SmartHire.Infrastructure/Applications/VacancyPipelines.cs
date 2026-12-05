using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class VacancyPipelines(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IVacancyPipelines
{
    public async Task<Result<VacancyPipelineDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure("forbidden");
        }

        var scoped = await (from vacancy in database.VacanciesVisibleTo(actor).AsNoTracking()
                            join pipeline in database.Set<VacancyPipeline>().AsNoTracking()
                                on new { vacancy.OrganizationId, VacancyId = vacancy.Id } equals new { pipeline.OrganizationId, pipeline.VacancyId }
                                into selections
                            from selection in selections.DefaultIfEmpty()
                            where vacancy.Id == id
                            select new { vacancy.Id, Selection = selection }).SingleOrDefaultAsync(cancellationToken);
        if (scoped is null)
        {
            return Failure("not_found");
        }

        var current = scoped.Selection;
        if (current is null)
        {
            return new Result<VacancyPipelineDetail>.Success(new(id, 0, null, null));
        }

        var revision = await database.Set<StoredPipelineRevision>().AsNoTracking().SingleAsync(row => row.OrganizationId == current.OrganizationId
            && row.TemplateId == current.TemplateId && row.Version == current.TemplateVersion, cancellationToken);
        return await ToResultAsync(current, revision, cancellationToken);
    }

    public async Task<Result<VacancyPipelineDetail>> AssignAsync(SessionActor actor, Guid id, AssignVacancyPipelineRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Failure("forbidden");
        }

        if (request.TemplateId == Guid.Empty)
        {
            return Failure("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        if (!await database.VacanciesVisibleTo(actor).AnyAsync(row => row.Id == id, cancellationToken))
        {
            return Failure("not_found");
        }

        var current = await database.Set<VacancyPipeline>().SingleOrDefaultAsync(row => row.OrganizationId == organization
            && row.VacancyId == id, cancellationToken);
        if ((current?.Version ?? 0) != request.Version)
        {
            return Failure("version_conflict");
        }

        var revision = await PipelineTemplates.FindActiveRevisionAsync(database, organization, request.TemplateId, request.TemplateVersion, cancellationToken);
        if (revision is null)
        {
            return Failure("not_found");
        }

        var now = clock.SubmissionTime();
        if (current is null)
        {
            current = new VacancyPipeline(organization, id, revision.TemplateId, revision.Version, now);
            database.Add(current);
        }
        else
        {
            current.Assign(revision.TemplateId, revision.Version, now);
        }

        var result = await ToResultAsync(current, revision, cancellationToken);
        try
        {
            await audit.RecordAsync("vacancy_pipeline_assigned", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return result;
    }

    private async Task<Result<VacancyPipelineDetail>> ToResultAsync(VacancyPipeline current, StoredPipelineRevision revision,
        CancellationToken cancellationToken) => new Result<VacancyPipelineDetail>.Success(new(current.VacancyId, current.Version, current.UpdatedAt,
            await PipelineTemplates.ReadRevisionAsync(database, revision, cancellationToken)));

    private static Result<VacancyPipelineDetail> Failure(string code) => new Result<VacancyPipelineDetail>.Failure(code);
}
