namespace SmartHire.Domain.Onboarding;

public sealed class OnboardingTask(Guid id, Guid organizationId, Guid onboardingId, Guid assigneeMembershipId, string title,
    bool required, DateOnly? dueDate, DateTimeOffset createdAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid OnboardingId { get; private set; } = onboardingId;
    public Guid AssigneeMembershipId { get; private set; } = assigneeMembershipId;
    public string Title { get; private set; } = title;
    public bool Required { get; private set; } = required;
    public DateOnly? DueDate { get; private set; } = dueDate;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public DateTimeOffset? CompletedAt { get; private set; }
    public int Version { get; private set; } = 1;

    public void SetCompletion(bool completed, DateTimeOffset now)
    {
        if (completed != CompletedAt.HasValue)
        {
            CompletedAt = completed ? now : null;
            Version = checked(Version + 1);
        }
    }
}
