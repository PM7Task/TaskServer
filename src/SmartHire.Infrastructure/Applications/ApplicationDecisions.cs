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

internal sealed class ApplicationDecisions(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IApplicationDecisions
{
    public async Task<Result<ApplicationDecisionReceipt>> DecideAsync(SessionActor actor, Guid id, ApplicationDecisionRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.HiringManager)
        {
            return Failure("forbidden");
        }

        var isShortlist = request.Decision == ApplicationDecision.Shortlist;
        if (request.Decision is not (ApplicationDecision.Shortlist or ApplicationDecision.Reject) || string.IsNullOrWhiteSpace(request.Reason)
            || (isShortlist ? request.StageId.HasValue : request.StageId.GetValueOrDefault() == Guid.Empty))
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

        if (!application.CanReview)
        {
            return Failure("invalid_transition");
        }

        var reason = request.Reason.Trim();
        var now = clock.SubmissionTime();
        if (isShortlist)
        {
            if (await Shortlists(database).AnyAsync(row => row.OrganizationId == organization && row.ApplicationId == id, cancellationToken))
            {
                return Failure("already_shortlisted");
            }

            application.Shortlist(now);
        }
        else
        {
            var targets = await ApplicationTransitions.ReadTargetsAsync(database, application, cancellationToken);
            var target = targets.SingleOrDefault(stage => stage.Id == request.StageId && stage.CanonicalStage == ApplicationStage.Rejected);
            if (target is null)
            {
                return Failure("invalid_transition");
            }

            application.Advance(target, reason, now);
            database.AddApplicationEvent(application, ApplicationOutboxEvent.StageChanged, reason);
        }

        var decision = request.Decision!.Value;
        database.Add(new StoredApplicationDecision(organization, id, application.Version, actor.MembershipId!.Value, decision, reason,
            application.UpdatedAt));
        try
        {
            await audit.RecordAsync(isShortlist ? "application_shortlisted" : "application_rejected_by_manager", true, cancellationToken,
                actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return new Result<ApplicationDecisionReceipt>.Success(new(id, decision, application.Version, application.StageId,
            application.CanonicalStage, application.UpdatedAt));
    }

    internal static IQueryable<StoredApplicationDecision> Shortlists(SmartHireDbContext database) =>
        database.Set<StoredApplicationDecision>().AsNoTracking().Where(row => row.Decision == ApplicationDecision.Shortlist);

    private static Result<ApplicationDecisionReceipt> Failure(string code) => new Result<ApplicationDecisionReceipt>.Failure(code);
}
