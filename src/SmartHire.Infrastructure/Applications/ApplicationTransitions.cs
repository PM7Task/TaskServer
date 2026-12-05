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

internal sealed class ApplicationTransitions(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IApplicationTransitions
{
    public async Task<Result<ApplicationTransitionReceipt>> TransitionAsync(SessionActor actor, Guid id, TransitionApplicationRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Failure("forbidden");
        }

        if (request.StageId == Guid.Empty)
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

        var application = await database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor)).AsTracking()
            .SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (application is null)
        {
            return Failure("not_found");
        }

        if (application.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        var stages = await ReadTargetsAsync(database, application, cancellationToken);
        var target = stages.SingleOrDefault(stage => stage.Id == request.StageId);
        if (target is null)
        {
            return Failure("invalid_transition");
        }

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        if (target.CanonicalStage == ApplicationStage.Rejected && reason is null)
        {
            return Failure("rejection_reason_required");
        }

        application.Advance(target, reason, clock.SubmissionTime());
        database.AddApplicationEvent(application, reason);
        try
        {
            await audit.RecordAsync("application_stage_changed", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return new Result<ApplicationTransitionReceipt>.Success(new(application.Id, application.StageId, application.CanonicalStage,
            application.StatusReason, application.Version, application.UpdatedAt, application.StageDueAt, application.StageAssigneeRole));
    }

    internal static async Task<IReadOnlyList<PipelineStageDefinition>> ReadTargetsAsync(SmartHireDbContext database,
        CandidateApplication application, CancellationToken cancellationToken)
    {
        if (!application.CanWithdraw)
        {
            return [];
        }

        if (application.PipelineTemplateId is null)
        {
            return DefaultApplicationPipeline.NextStages(application.CanonicalStage);
        }

        return await (from edge in database.Set<StoredPipelineTransition>().AsNoTracking()
                      join stage in database.Set<StoredPipelineStage>().AsNoTracking()
                          on new { edge.OrganizationId, edge.TemplateId, edge.Version, StageId = edge.ToStageId }
                          equals new { stage.OrganizationId, stage.TemplateId, stage.Version, stage.StageId }
                      where edge.OrganizationId == application.OrganizationId && edge.TemplateId == application.PipelineTemplateId
                          && edge.Version == application.PipelineTemplateVersion && edge.FromStageId == application.StageId
                          && stage.CanonicalStage != ApplicationStage.Withdrawn
                      orderby stage.Position
                      select new PipelineStageDefinition(stage.StageId, stage.Name, stage.CanonicalStage, stage.SlaHours, stage.AssigneeRole))
            .ToArrayAsync(cancellationToken);
    }

    private static Result<ApplicationTransitionReceipt> Failure(string code) => new Result<ApplicationTransitionReceipt>.Failure(code);
}
