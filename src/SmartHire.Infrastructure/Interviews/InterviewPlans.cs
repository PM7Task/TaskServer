using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewPlans(SmartHireDbContext database, InterviewScheduling scheduling, TimeProvider clock, AuthPersistence audit) : IInterviewPlans
{
    public async Task<Result<StaffInterviewPlan>> GetStaffAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Fail<StaffInterviewPlan>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (interview is null)
        {
            return Fail<StaffInterviewPlan>("not_found");
        }

        var (planVersion, plan) = await ReadPlanAsync(interview, cancellationToken);
        return new Result<StaffInterviewPlan>.Success(new(id, interview.Version, planVersion, plan.Questions, plan.Criteria));
    }

    public async Task<Result<InterviewerPlan>> GetInterviewerAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!InterviewScheduling.IsStaff(actor) || actor.Role != UserRole.Interviewer)
        {
            return Fail<InterviewerPlan>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (interview is null)
        {
            return Fail<InterviewerPlan>("not_found");
        }

        var (planVersion, plan) = await ReadPlanAsync(interview, cancellationToken);
        var criteria = plan.Criteria.Where(row => row.InterviewerMembershipIds.Contains(actor.MembershipId!.Value))
            .Select(row => new InterviewerCriterion(row.Id, row.Name)).ToArray();
        return new Result<InterviewerPlan>.Success(new(id, interview.Version, planVersion, plan.Questions, criteria));
    }

    public async Task<Result<StaffInterviewPlan>> UpdateAsync(SessionActor actor, Guid id, UpdateInterviewPlanRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return Fail<StaffInterviewPlan>("forbidden");
        }

        if (Normalize(request.Plan) is not { } plan)
        {
            return Fail<StaffInterviewPlan>("invalid_plan");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Fail<StaffInterviewPlan>("forbidden");
        }

        var interview = await scheduling.Visible(actor).AsTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (interview is null)
        {
            return Fail<StaffInterviewPlan>("not_found");
        }

        if (interview.Version != request.Version)
        {
            return Fail<StaffInterviewPlan>("version_conflict");
        }

        if (!interview.CanEditPlan(clock.SubmissionTime()))
        {
            return Fail<StaffInterviewPlan>("invalid_transition");
        }

        var assigned = plan.Criteria.SelectMany(criterion => criterion.InterviewerMembershipIds).Distinct().ToArray();
        if (assigned.Length != 0 && !await PanelMatchesAsync(interview, assigned, cancellationToken))
        {
            return Fail<StaffInterviewPlan>("invalid_participant");
        }

        var now = clock.SubmissionTime();
        if (!interview.CanEditPlan(now))
        {
            return Fail<StaffInterviewPlan>("invalid_transition");
        }

        interview.RevisePlan(now);
        database.Add(new StoredInterviewPlan(organization, id, interview.Version, actor.MembershipId!.Value, JsonSerializer.Serialize(plan), now));
        try
        {
            await audit.RecordAsync("interview_plan_revised", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Fail<StaffInterviewPlan>("version_conflict");
        }

        return new Result<StaffInterviewPlan>.Success(new(id, interview.Version, interview.Version, plan.Questions, plan.Criteria));
    }

    internal async Task<(int? Version, InterviewPlanDraft Plan)> ReadPlanAsync(Interview interview, CancellationToken cancellationToken)
    {
        var stored = await database.Set<StoredInterviewPlan>().AsNoTracking().Where(row => row.OrganizationId == interview.OrganizationId
            && row.InterviewId == interview.Id && row.Version <= interview.Version).OrderByDescending(row => row.Version)
            .FirstOrDefaultAsync(cancellationToken);
        return stored is null ? (null, new InterviewPlanDraft([], []))
            : (stored.Version, JsonSerializer.Deserialize<InterviewPlanDraft>(stored.Content)!);
    }

    private async Task<bool> PanelMatchesAsync(Interview interview, Guid[] membershipIds, CancellationToken cancellationToken)
    {
        var panelCount = await database.Set<InterviewReservation>().AsNoTracking().CountAsync(row => row.OrganizationId == interview.OrganizationId
            && row.InterviewId == interview.Id && row.ReleasedAt == null && row.MembershipId.HasValue && membershipIds.Contains(row.MembershipId.Value),
            cancellationToken);
        if (panelCount != membershipIds.Length)
        {
            return false;
        }

        var department = await (from application in database.Set<CandidateApplication>().AsNoTracking()
                                join vacancy in database.Set<Vacancy>().AsNoTracking() on new { application.OrganizationId, application.VacancyId }
                                    equals new { vacancy.OrganizationId, VacancyId = vacancy.Id }
                                where application.OrganizationId == interview.OrganizationId && application.Id == interview.ApplicationId
                                select vacancy.DepartmentId).SingleAsync(cancellationToken);
        foreach (var membershipId in membershipIds)
        {
            if (!await database.AssignmentAppliesAsync(interview.OrganizationId, department, membershipId, UserRole.Interviewer, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private static InterviewPlanDraft? Normalize(InterviewPlanDraft draft)
    {
        if (draft.Questions.Any(question => string.IsNullOrWhiteSpace(question) || question.Length > 1000 || question.Contains('\0'))
            || draft.Criteria.Any(row => row is null || row.Id == Guid.Empty || row.InterviewerMembershipIds.Contains(Guid.Empty)
                || row.InterviewerMembershipIds.Distinct().Count() != row.InterviewerMembershipIds.Length)
            || draft.Criteria.Select(row => row.Id).Distinct().Count() != draft.Criteria.Length
            || draft.Criteria.Select(row => row.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != draft.Criteria.Length)
        {
            return null;
        }

        return new InterviewPlanDraft(draft.Questions.Select(question => question.Trim()).ToArray(),
            draft.Criteria.Select(row => row with { Name = row.Name.Trim(), InterviewerMembershipIds = row.InterviewerMembershipIds.Order().ToArray() })
                .ToArray());
    }

    private static Result<T> Fail<T>(string code) => new Result<T>.Failure(code);
}
