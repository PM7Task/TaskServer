using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Interviews;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Interviews;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Interviews;

internal sealed class InterviewEvaluations(SmartHireDbContext database, InterviewScheduling scheduling, InterviewPlans plans,
    TimeProvider clock, AuthPersistence audit) : IInterviewEvaluations
{
    public async Task<Result<InterviewEvaluationSummary>> ListAsync(SessionActor actor, Guid interviewId, CancellationToken cancellationToken)
    {
        if (!InterviewScheduling.IsStaff(actor) || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure<InterviewEvaluationSummary>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == interviewId, cancellationToken);
        if (interview is null)
        {
            return Failure<InterviewEvaluationSummary>("not_found");
        }

        var round = await Round(interview).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        var planVersion = round?.PlanVersion ?? (await plans.ReadPlanAsync(interview, cancellationToken)).Version;
        return new Result<InterviewEvaluationSummary>.Success(await ReadSummaryAsync(interview, round, planVersion, actor, cancellationToken));
    }

    public Task<Result<Evaluation>> CreateAsync(SessionActor actor, Guid interviewId, EvaluationDraft request, CancellationToken cancellationToken) =>
        SaveAsync(actor, interviewId, null, null, request, null, cancellationToken);

    public Task<Result<Evaluation>> UpdateAsync(SessionActor actor, Guid interviewId, Guid evaluationId, UpdateEvaluationRequest request,
        CancellationToken cancellationToken) => SaveAsync(actor, interviewId, evaluationId, request.Version, request.Draft,
        request.RevisionReason, cancellationToken);

    public Task<Result<Evaluation>> SubmitAsync(SessionActor actor, Guid interviewId, Guid evaluationId, SubmitEvaluationRequest request,
        CancellationToken cancellationToken) => SaveAsync(actor, interviewId, evaluationId, request.Version, null, null, cancellationToken);

    private async Task<Result<Evaluation>> SaveAsync(SessionActor actor, Guid interviewId, Guid? evaluationId, int? version,
        EvaluationDraft? draft, string? revisionReason, CancellationToken cancellationToken)
    {
        if (!InterviewScheduling.IsStaff(actor) || actor.Role != UserRole.Interviewer)
        {
            return Failure<Evaluation>("forbidden");
        }

        var organizationId = actor.OrganizationId!.Value;
        var evaluatorId = actor.MembershipId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organizationId, cancellationToken))
        {
            return Failure<Evaluation>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == interviewId, cancellationToken);
        if (interview is null)
        {
            return Failure<Evaluation>("not_found");
        }

        var own = Evaluations(interview).Where(row => row.EvaluatorMembershipId == evaluatorId);
        var evaluation = await own.SingleOrDefaultAsync(cancellationToken);
        if (evaluationId.HasValue && evaluation?.Id != evaluationId)
        {
            return Failure<Evaluation>("not_found");
        }

        if (!evaluationId.HasValue && evaluation is not null)
        {
            return Failure<Evaluation>("evaluation_exists");
        }

        if (version.HasValue && evaluation?.Version != version)
        {
            return Failure<Evaluation>("version_conflict");
        }

        var now = clock.SubmissionTime();
        var round = await Round(interview).SingleOrDefaultAsync(cancellationToken);
        var correction = round?.ClosedAt is not null && evaluation?.Status == EvaluationStatus.Locked && draft is not null;
        // The plan and the schedule cannot be revised after this boundary.
        if (interview.StartAt is null || interview.StartAt > now || interview.Status is InterviewStatus.Cancelled or InterviewStatus.NoShow
            || (!correction && (round?.ClosedAt is not null || evaluation?.Status != EvaluationStatus.Draft && evaluation is not null)))
        {
            return Failure<Evaluation>("invalid_transition");
        }

        var (planVersion, plan) = await plans.ReadPlanAsync(interview, cancellationToken);
        var assigned = plan.Criteria.Where(row => row.InterviewerMembershipIds.Contains(evaluatorId)).Select(row => row.Id).ToHashSet();
        if (planVersion is null || assigned.Count == 0)
        {
            return Failure<Evaluation>("invalid_transition");
        }

        var reason = Normalize(revisionReason);
        if (correction != (reason is not null) || reason?.Contains('\0') == true || draft is not null && (draft.Comment?.Contains('\0') == true
            || draft.CriteriaScores.Any(score => score is null || !assigned.Contains(score.CriterionId) || score.Score is < 1 or > 5)
            || draft.CriteriaScores.Select(score => score.CriterionId).Distinct().Count() != draft.CriteriaScores.Length))
        {
            return Failure<Evaluation>("invalid_evaluation");
        }

        var create = evaluation is null;
        if (create)
        {
            if (round is null)
            {
                database.Add(new InterviewEvaluationRound(organizationId, interviewId, planVersion.Value));
            }

            evaluation = new InterviewEvaluation(Guid.NewGuid(), organizationId, interviewId, evaluatorId, now, Normalize(draft!.Comment));
            database.Add(evaluation);
        }

        var current = create ? [] : await Scores(organizationId).Where(row => row.EvaluationId == evaluation!.Id).ToArrayAsync(cancellationToken);
        if (correction && (string.IsNullOrWhiteSpace(draft!.Comment) || draft.CriteriaScores.Length != assigned.Count))
        {
            return Failure<Evaluation>("evaluation_incomplete");
        }

        EvaluationCriterionScore[] scores;
        if (draft is null)
        {
            if (string.IsNullOrWhiteSpace(evaluation!.Comment) || !assigned.SetEquals(current.Select(row => row.CriterionId)))
            {
                return Failure<Evaluation>("evaluation_incomplete");
            }

            evaluation.Submit(now);
            scores = ToScores(current);
        }
        else
        {
            if (correction)
            {
                database.Add(new StoredEvaluationRevision(organizationId, evaluation!.Id, evaluation.Version, evaluatorId,
                    JsonSerializer.Serialize(ToEvaluation(evaluation, ToScores(current))), reason!, now));
                evaluation.Correct(draft.Comment!.Trim());
            }
            else if (!create)
            {
                evaluation!.Revise(Normalize(draft.Comment));
            }

            scores = ReplaceScores(evaluation!, current, draft.CriteriaScores);
        }

        var code = correction ? "interview_evaluation_corrected"
            : create ? "interview_evaluation_created"
            : draft is null ? "interview_evaluation_submitted" : "interview_evaluation_updated";
        if (!await RecordAsync(actor, organizationId, code, cancellationToken))
        {
            return Failure<Evaluation>("version_conflict");
        }

        await transaction.CommitAsync(cancellationToken);
        return new Result<Evaluation>.Success(ToEvaluation(evaluation!, scores));
    }

    public async Task<Result<InterviewEvaluationSummary>> CloseAsync(SessionActor actor, Guid interviewId, CloseEvaluationRoundRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.HiringManager || !actor.CanReadVacancies())
        {
            return Failure<InterviewEvaluationSummary>("forbidden");
        }

        if (request.Decision is not InterviewRoundDecision decision || Normalize(request.Reason) is not { } reason
            || reason.Contains('\0') || request.OverrideReason?.Contains('\0') == true)
        {
            return Failure<InterviewEvaluationSummary>("invalid_input");
        }

        var organizationId = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organizationId, cancellationToken))
        {
            return Failure<InterviewEvaluationSummary>("forbidden");
        }

        var interview = await scheduling.Visible(actor).SingleOrDefaultAsync(row => row.Id == interviewId, cancellationToken);
        if (interview is null)
        {
            return Failure<InterviewEvaluationSummary>("not_found");
        }

        var round = await Round(interview).SingleOrDefaultAsync(cancellationToken);
        if (request.Version != (round?.Version ?? 1))
        {
            return Failure<InterviewEvaluationSummary>("version_conflict");
        }

        if (interview.Status != InterviewStatus.Completed || round?.ClosedAt is not null)
        {
            return Failure<InterviewEvaluationSummary>("invalid_transition");
        }

        var (planVersion, plan) = await plans.ReadPlanAsync(interview, cancellationToken);
        if (planVersion is null || plan.Criteria.Length == 0)
        {
            return Failure<InterviewEvaluationSummary>("invalid_transition");
        }

        var submitted = await Evaluations(interview).Where(row => row.Status == EvaluationStatus.Submitted).ToArrayAsync(cancellationToken);
        var missing = plan.Criteria.SelectMany(row => row.InterviewerMembershipIds).Except(submitted.Select(row => row.EvaluatorMembershipId))
            .Order().ToArray();
        var overrideReason = Normalize(request.OverrideReason);
        if (missing.Length != 0 && overrideReason is null)
        {
            return Failure<InterviewEvaluationSummary>("evaluations_missing");
        }

        if (missing.Length == 0 && overrideReason is not null)
        {
            return Failure<InterviewEvaluationSummary>("invalid_input");
        }

        if (round is null)
        {
            round = new InterviewEvaluationRound(organizationId, interviewId, planVersion.Value);
            database.Add(round);
        }

        round.Close(decision, reason, overrideReason, missing, actor.MembershipId!.Value, clock.SubmissionTime());
        foreach (var item in submitted)
        {
            item.Lock();
        }

        if (!await RecordAsync(actor, organizationId, "interview_evaluation_round_closed", cancellationToken))
        {
            return Failure<InterviewEvaluationSummary>("version_conflict");
        }

        var result = await ReadSummaryAsync(interview, round, planVersion, actor, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new Result<InterviewEvaluationSummary>.Success(result);
    }

    private async Task<InterviewEvaluationSummary> ReadSummaryAsync(Interview interview, InterviewEvaluationRound? round, int? planVersion,
        SessionActor actor, CancellationToken cancellationToken)
    {
        var ownMembership = actor.Role == UserRole.Interviewer ? actor.MembershipId : null;
        var closed = round?.ClosedAt is not null;
        var evaluations = await Evaluations(interview).AsNoTracking().Where(row =>
                row.EvaluatorMembershipId == ownMembership || closed && row.Status == EvaluationStatus.Locked)
            .OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToArrayAsync(cancellationToken);
        var ids = evaluations.Select(row => row.Id).ToArray();
        var scores = ids.Length == 0 ? [] : await Scores(interview.OrganizationId).AsNoTracking().Where(row => ids.Contains(row.EvaluationId))
            .ToArrayAsync(cancellationToken);
        var scoresByEvaluation = scores.ToLookup(row => row.EvaluationId);
        var outcome = round is { ClosedAt: DateTimeOffset closedAt, Decision: InterviewRoundDecision decision }
            ? new EvaluationRoundOutcome(decision, round.Reason!, round.OverrideReason, round.MissingEvaluatorMembershipIds, closedAt) : null;
        return new InterviewEvaluationSummary(interview.Id, planVersion, round?.Version ?? 1, outcome,
            evaluations.Select(row => ToEvaluation(row, ToScores(scoresByEvaluation[row.Id]))).ToArray());
    }

    private EvaluationCriterionScore[] ReplaceScores(InterviewEvaluation evaluation, StoredEvaluationScore[] current,
        EvaluationCriterionScore[] requested)
    {
        var existingByCriterion = current.ToDictionary(row => row.CriterionId);
        foreach (var score in requested)
        {
            if (existingByCriterion.Remove(score.CriterionId, out var stored))
            {
                stored.Score = score.Score;
            }
            else
            {
                database.Add(new StoredEvaluationScore(evaluation.OrganizationId, evaluation.Id, score.CriterionId) { Score = score.Score });
            }
        }

        database.RemoveRange(existingByCriterion.Values);
        return requested.OrderBy(score => score.CriterionId).ToArray();
    }

    private IQueryable<InterviewEvaluationRound> Round(Interview interview) => database.Set<InterviewEvaluationRound>()
        .Where(row => row.OrganizationId == interview.OrganizationId && row.InterviewId == interview.Id);

    private IQueryable<InterviewEvaluation> Evaluations(Interview interview) => database.Set<InterviewEvaluation>()
        .Where(row => row.OrganizationId == interview.OrganizationId && row.InterviewId == interview.Id);

    private IQueryable<StoredEvaluationScore> Scores(Guid organizationId) => database.Set<StoredEvaluationScore>()
        .Where(row => row.OrganizationId == organizationId);

    private async Task<bool> LockContextAsync(SessionActor actor, Guid organizationId, CancellationToken cancellationToken) =>
        await database.LockOrganizationAsync(organizationId, cancellationToken) is not null
        && await database.VacancyMembershipStillActiveAsync(actor, cancellationToken);

    private async Task<bool> RecordAsync(SessionActor actor, Guid organizationId, string code, CancellationToken cancellationToken)
    {
        try
        {
            await audit.RecordAsync(code, true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static EvaluationCriterionScore[] ToScores(IEnumerable<StoredEvaluationScore> scores) => scores.OrderBy(row => row.CriterionId)
        .Select(row => new EvaluationCriterionScore(row.CriterionId, row.Score)).ToArray();

    private static Evaluation ToEvaluation(InterviewEvaluation row, EvaluationCriterionScore[] scores) =>
        new(row.Id, row.InterviewId, row.EvaluatorMembershipId, scores, row.Comment, row.Status, row.Version);

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
}
