namespace SmartHire.Domain.Assessments;

public sealed class AssessmentAssignment(Guid id, Guid organizationId, Guid applicationId, Guid templateId, int templateVersion,
    Guid assignedByMembershipId, DateTimeOffset assignedAt, DateTimeOffset dueAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid ApplicationId { get; private set; } = applicationId;
    public Guid TemplateId { get; private set; } = templateId;
    public int TemplateVersion { get; private set; } = templateVersion;
    public Guid AssignedByMembershipId { get; private set; } = assignedByMembershipId;
    public DateTimeOffset AssignedAt { get; private set; } = assignedAt;
    public DateTimeOffset DueAt { get; private set; } = dueAt;
    public AssessmentStatus Status { get; private set; } = AssessmentStatus.Assigned;
    public int Version { get; private set; } = 1;
    public DateTimeOffset? SubmittedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancellationReason { get; private set; }

    public AssessmentStatus StatusAt(DateTimeOffset now) => Status == AssessmentStatus.Assigned && DueAt <= now
        ? AssessmentStatus.Expired : Status;

    public void Expire(DateTimeOffset now)
    {
        if (Status != AssessmentStatus.Assigned || DueAt > now)
        {
            throw new InvalidOperationException("Only an outstanding assignment past its deadline can expire.");
        }

        Status = AssessmentStatus.Expired;
        Version = checked(Version + 1);
    }

    public void Cancel(DateTimeOffset now, string reason)
    {
        if (StatusAt(now) != AssessmentStatus.Assigned || string.IsNullOrWhiteSpace(reason))
        {
            throw new InvalidOperationException("Only an open assignment can be cancelled with a reason.");
        }

        Status = AssessmentStatus.Cancelled;
        CancelledAt = now;
        CancellationReason = reason;
        Version = checked(Version + 1);
    }

    public void Submit(DateTimeOffset now)
    {
        if (StatusAt(now) != AssessmentStatus.Assigned)
        {
            throw new InvalidOperationException("Only an open assignment can be submitted.");
        }

        Status = AssessmentStatus.Submitted;
        SubmittedAt = now;
        Version = checked(Version + 1);
    }

    public void RecordReview()
    {
        if (Status != AssessmentStatus.Submitted)
        {
            throw new InvalidOperationException("Only a submitted assignment can be reviewed.");
        }

        Status = AssessmentStatus.Reviewed;
        Version = checked(Version + 1);
    }
}
