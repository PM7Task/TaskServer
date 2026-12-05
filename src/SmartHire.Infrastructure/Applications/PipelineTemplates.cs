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

internal sealed class PipelineTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IPipelineTemplates
{
    public async Task<Result<PagedResult<PipelineTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<PipelineTemplateSummary>>.Failure("forbidden");
        }

        var rows = from template in Active(database, actor.OrganizationId!.Value).AsNoTracking()
                   join revision in database.Set<StoredPipelineRevision>().AsNoTracking()
                       on new { template.OrganizationId, TemplateId = template.Id, template.Version }
                       equals new { revision.OrganizationId, revision.TemplateId, revision.Version }
                   orderby template.UpdatedAt descending, template.Id
                   select new PipelineTemplateSummary(template.Id, revision.Name, template.Version, template.UpdatedAt);
        return new Result<PagedResult<PipelineTemplateSummary>>.Success(await DatabasePaging.ReadAsync(rows, page, cancellationToken));
    }

    public async Task<Result<PipelineTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure("forbidden");
        }

        var row = await FindActiveRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return row is null ? Failure("not_found")
            : new Result<PipelineTemplateDetail>.Success(await ReadRevisionAsync(database, row, cancellationToken));
    }

    internal static Task<StoredPipelineRevision?> FindActiveRevisionAsync(SmartHireDbContext database, Guid organization, Guid id,
        int? version, CancellationToken cancellationToken) =>
        (from template in Active(database, organization).AsNoTracking()
         join revision in database.Set<StoredPipelineRevision>().AsNoTracking() on new { template.OrganizationId, TemplateId = template.Id }
             equals new { revision.OrganizationId, revision.TemplateId }
         where template.Id == id && revision.Version == (version ?? template.Version)
         select revision).SingleOrDefaultAsync(cancellationToken);

    internal static async Task<PipelineTemplateDetail> ReadRevisionAsync(SmartHireDbContext database, StoredPipelineRevision row,
        CancellationToken cancellationToken)
    {
        var stages = await database.Set<StoredPipelineStage>().AsNoTracking()
            .Where(stage => stage.OrganizationId == row.OrganizationId && stage.TemplateId == row.TemplateId && stage.Version == row.Version)
            .OrderBy(stage => stage.Position).ToArrayAsync(cancellationToken);
        var transitions = await database.Set<StoredPipelineTransition>().AsNoTracking()
            .Where(edge => edge.OrganizationId == row.OrganizationId && edge.TemplateId == row.TemplateId && edge.Version == row.Version)
            .OrderBy(edge => edge.FromStageId).ThenBy(edge => edge.ToStageId)
            .Select(edge => new PipelineTransitionDefinition(edge.FromStageId, edge.ToStageId)).ToArrayAsync(cancellationToken);
        return ToDetail(row, stages.Select(stage => stage.ToDefinition()).ToArray(), transitions);
    }

    public Task<Result<PipelineTemplateDetail>> CreateAsync(SessionActor actor, PipelineTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync(actor, "pipeline_template_created", organization =>
        {
            var template = new PipelineTemplate(Guid.NewGuid(), organization, clock.SubmissionTime());
            var result = AddRevision(actor, template, request);
            if (result is Result<PipelineTemplateDetail>.Success)
            {
                database.Add(template);
            }

            return Task.FromResult(result);
        }, cancellationToken);

    public Task<Result<PipelineTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdatePipelineTemplateRequest request,
        CancellationToken cancellationToken) => WriteAsync(actor, "pipeline_template_revised", async organization =>
        {
            var template = await Active(database, organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return Failure("not_found");
            }

            if (template.Version != request.Version)
            {
                return Failure("version_conflict");
            }

            template.Revise(clock.SubmissionTime());
            return AddRevision(actor, template, request.Draft);
        }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "pipeline_template_archived", async organization =>
        {
            var template = await Active(database, organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return new Result<bool>.Failure("not_found");
            }

            if (template.Version != version)
            {
                return new Result<bool>.Failure("version_conflict");
            }

            template.Archive(clock.SubmissionTime());
            return new Result<bool>.Success(true);
        }, cancellationToken);

    private static IQueryable<PipelineTemplate> Active(SmartHireDbContext database, Guid organization) =>
        database.Set<PipelineTemplate>().Where(row => row.OrganizationId == organization && row.ArchivedAt == null);

    private Result<PipelineTemplateDetail> AddRevision(SessionActor actor, PipelineTemplate template, PipelineTemplateDraft request)
    {
        if (request.Stages.Any(stage => stage?.CanonicalStage is null))
        {
            return Failure("invalid_pipeline");
        }

        var graph = PipelineDefinition.TryCreate(request.Stages.Select(stage => stage.ToDefinition()).ToArray(), request.Transitions);
        if (graph is null)
        {
            return Failure("invalid_pipeline");
        }

        var row = new StoredPipelineRevision(template.OrganizationId, template.Id, template.Version, request.Name.Trim(),
            actor.MembershipId!.Value, template.UpdatedAt);
        database.Add(row);
        database.AddRange(graph.Stages.Select((stage, position) => new StoredPipelineStage(row.OrganizationId, row.TemplateId, row.Version,
            stage.Id, position, stage.Name, stage.CanonicalStage, stage.SlaHours, stage.AssigneeRole)));
        var orderedEdges = graph.Transitions.OrderBy(edge => edge.FromStageId).ThenBy(edge => edge.ToStageId).ToArray();
        database.AddRange(orderedEdges.Select(edge => new StoredPipelineTransition(row.OrganizationId, row.TemplateId, row.Version,
            edge.FromStageId, edge.ToStageId)));
        return new Result<PipelineTemplateDetail>.Success(ToDetail(row, graph.Stages.ToArray(), orderedEdges));
    }

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string eventCode, Func<Guid, Task<Result<T>>> apply,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Admin)
        {
            return new Result<T>.Failure("forbidden");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<T>.Failure("forbidden");
        }

        var result = await apply(organization);
        if (result is Result<T>.Success)
        {
            try
            {
                await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new Result<T>.Failure("version_conflict");
            }
        }

        return result;
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr;

    private static PipelineTemplateDetail ToDetail(StoredPipelineRevision row, PipelineStageDefinition[] stages,
        PipelineTransitionDefinition[] transitions) => new(row.TemplateId, row.Version,
            row.CreatedAt, new PipelineTemplateDraft(row.Name, stages.Select(stage => new PipelineStageDraft(stage.Id, stage.Name,
                stage.CanonicalStage, stage.SlaHours, stage.AssigneeRole)).ToArray(), transitions));

    private static Result<PipelineTemplateDetail> Failure(string code) => new Result<PipelineTemplateDetail>.Failure(code);
}
