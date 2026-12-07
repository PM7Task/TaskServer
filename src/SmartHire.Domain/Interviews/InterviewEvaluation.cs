namespace SmartHire.Domain.Interviews;

public enum InterviewRoundDecision { Advance, Hold, Reject }

public sealed class InterviewEvaluation(Guid id, Guid organizationId, Guid interviewId, Guid evaluatorMembershipId,
    DateTimeOffset createdAt, string? comment)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid InterviewId { get; private set; } = interviewId;
    public Guid EvaluatorMembershipId { get; private set; } = evaluatorMembershipId;
    public EvaluationStatus Status { get; private set; } = EvaluationStatus.Draft;
    public int Version { get; private set; } = 1;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public DateTimeOffset? SubmittedAt { get; private set; }
    public string? Comment { get; private set; } = comment;

    public void Revise(string? comment)
    {
        EnsureDraft();
        Comment = comment;
        Version = checked(Version + 1);
    }

    public void Submit(DateTimeOffset now)
    {
        EnsureDraft();
        if (string.IsNullOrWhiteSpace(Comment))
        {
            throw new InvalidOperationException("A submitted evaluation requires a comment.");
        }

        Status = EvaluationStatus.Submitted;
        SubmittedAt = now;
        Version = checked(Version + 1);
    }

    public void Lock()
    {
        if (Status != EvaluationStatus.Submitted)
        {
            throw new InvalidOperationException("Only a submitted evaluation can be locked.");
        }

        Status = EvaluationStatus.Locked;
        Version = checked(Version + 1);
    }

    public void Correct(string comment)
    {
        if (Status != EvaluationStatus.Locked || string.IsNullOrWhiteSpace(comment))
        {
            throw new InvalidOperationException("A correction requires a locked evaluation and a comment.");
        }

        Comment = comment;
        Version = checked(Version + 1);
    }

    private void EnsureDraft()
    {
        if (Status != EvaluationStatus.Draft)
        {
            throw new InvalidOperationException("Only an evaluation draft can be changed.");
        }
    }
}

public sealed class InterviewEvaluationRound(Guid organizationId, Guid interviewId, int planVersion)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid InterviewId { get; private set; } = interviewId;
    public int PlanVersion { get; private set; } = planVersion;
    public int Version { get; private set; } = 1;
    public InterviewRoundDecision? Decision { get; private set; }
    public string? Reason { get; private set; }
    public string? OverrideReason { get; private set; }
    public Guid[] MissingEvaluatorMembershipIds { get; private set; } = [];
    public DateTimeOffset? ClosedAt { get; private set; }
    public Guid? ClosedByMembershipId { get; private set; }

    public void Close(InterviewRoundDecision decision, string reason, string? overrideReason, Guid[] missingMembershipIds,
        Guid closedBy, DateTimeOffset now)
    {
        if (ClosedAt.HasValue || string.IsNullOrWhiteSpace(reason)
            || (missingMembershipIds.Length != 0) != !string.IsNullOrWhiteSpace(overrideReason))
        {
            throw new InvalidOperationException("This evaluation round cannot be closed with the supplied decision.");
        }

        Decision = decision;
        Reason = reason;
        OverrideReason = overrideReason;
        MissingEvaluatorMembershipIds = missingMembershipIds;
        ClosedAt = now;
        ClosedByMembershipId = closedBy;
        Version = checked(Version + 1);
    }
}
