using System.Security.Cryptography;
using System.Text.Json;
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

        var application = await VisibleApplications(actor).AsTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        var result = await ApplyAsync(actor, application, request, cancellationToken);
        if (result is Result<ApplicationTransitionReceipt>.Failure)
        {
            return result;
        }

        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }
    }

    public async Task<Result<BulkApplicationTransitionReceipt>> BulkTransitionAsync(SessionActor actor, BulkApplicationTransitionRequest request,
        Guid key, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return BulkFailure("forbidden");
        }

        if (key == Guid.Empty || request.Items.Length is < 1 or > 50 || request.Items.Any(item => item is null)
            || request.Items.Select(item => item.ApplicationId).Distinct().Count() != request.Items.Length)
        {
            return BulkFailure("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return BulkFailure("forbidden");
        }

        var now = clock.SubmissionTime();
        var receipts = database.Set<StoredBulkApplicationTransition>().Where(row => row.OrganizationId == organization);
        await receipts.Where(row => row.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
        var existing = await receipts.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == actor.UserId && row.Key == key, cancellationToken);
        var visible = VisibleApplications(actor);
        if (existing is not null)
        {
            if (existing.MembershipId != actor.MembershipId || existing.RequestHash != hash)
            {
                return BulkFailure("idempotency_conflict");
            }

            var previous = JsonSerializer.Deserialize<BulkApplicationTransitionReceipt>(existing.Receipt)!;
            var succeeded = previous.Items.Where(item => item.Transition is not null).Select(item => item.ApplicationId).ToArray();
            if (succeeded.Length != 0 && await visible.CountAsync(row => succeeded.Contains(row.Id), cancellationToken) != succeeded.Length)
            {
                return BulkFailure("not_found");
            }

            return new Result<BulkApplicationTransitionReceipt>.Success(previous);
        }

        var ids = request.Items.Select(item => item.ApplicationId).ToArray();
        var rows = await visible.AsTracking().Where(row => ids.Contains(row.Id)).ToDictionaryAsync(row => row.Id, cancellationToken);
        var outcomes = new List<BulkApplicationTransitionOutcome>(request.Items.Length);
        foreach (var item in request.Items)
        {
            var result = item.ApplicationId == Guid.Empty
                ? Failure("invalid_input")
                : await ApplyAsync(actor, rows.GetValueOrDefault(item.ApplicationId), new(item.StageId, item.Version, item.Reason), cancellationToken);
            outcomes.Add(result is Result<ApplicationTransitionReceipt>.Success success
                ? new(item.ApplicationId, null, success.Value)
                : new(item.ApplicationId, ((Result<ApplicationTransitionReceipt>.Failure)result).Code, null));
        }

        var receipt = new BulkApplicationTransitionReceipt(outcomes);
        database.Add(new StoredBulkApplicationTransition(organization, actor.UserId, key, actor.MembershipId!.Value, hash,
            JsonSerializer.Serialize(receipt), now.AddHours(24)));
        try
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new Result<BulkApplicationTransitionReceipt>.Success(receipt);
        }
        catch (DbUpdateConcurrencyException)
        {
            return BulkFailure("version_conflict");
        }
    }

    private IQueryable<CandidateApplication> VisibleApplications(SessionActor actor) =>
        database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));

    private async Task<Result<ApplicationTransitionReceipt>> ApplyAsync(SessionActor actor, CandidateApplication? application,
        TransitionApplicationRequest request, CancellationToken cancellationToken)
    {
        if (request.StageId == Guid.Empty || request.Version < 1 || request.Reason is { Length: > 1000 } || request.Reason?.Contains('\0') == true)
        {
            return Failure("invalid_input");
        }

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
        database.AddApplicationEvent(application, ApplicationOutboxEvent.StageChanged, reason);
        audit.AddEvent("application_stage_changed", true, actor.UserId, actor.SessionId, application.OrganizationId);

        return new Result<ApplicationTransitionReceipt>.Success(new(application.Id, application.StageId, application.CanonicalStage,
            application.StatusReason, application.Version, application.UpdatedAt, application.StageDueAt, application.StageAssigneeRole));
    }

    internal static async Task<IReadOnlyList<PipelineStageDefinition>> ReadTargetsAsync(SmartHireDbContext database,
        CandidateApplication application, CancellationToken cancellationToken, bool hiredOnly = false)
    {
        if (!application.CanWithdraw)
        {
            return [];
        }

        if (application.PipelineTemplateId is null)
        {
            return hiredOnly ? [] : DefaultApplicationPipeline.NextStages(application.CanonicalStage);
        }

        return await (from edge in database.Set<StoredPipelineTransition>().AsNoTracking()
                      join stage in database.Set<StoredPipelineStage>().AsNoTracking()
                          on new { edge.OrganizationId, edge.TemplateId, edge.Version, StageId = edge.ToStageId }
                          equals new { stage.OrganizationId, stage.TemplateId, stage.Version, stage.StageId }
                      where edge.OrganizationId == application.OrganizationId && edge.TemplateId == application.PipelineTemplateId
                          && edge.Version == application.PipelineTemplateVersion && edge.FromStageId == application.StageId
                          && (hiredOnly ? stage.CanonicalStage == ApplicationStage.Hired
                              : stage.CanonicalStage != ApplicationStage.Withdrawn && stage.CanonicalStage != ApplicationStage.Hired)
                      orderby stage.Position
                      select new PipelineStageDefinition(stage.StageId, stage.Name, stage.CanonicalStage, stage.SlaHours, stage.AssigneeRole))
            .ToArrayAsync(cancellationToken);
    }

    private static Result<ApplicationTransitionReceipt> Failure(string code) => new Result<ApplicationTransitionReceipt>.Failure(code);

    private static Result<BulkApplicationTransitionReceipt> BulkFailure(string code) => new Result<BulkApplicationTransitionReceipt>.Failure(code);
}
