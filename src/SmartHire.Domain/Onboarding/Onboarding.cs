namespace SmartHire.Domain.Onboarding;

public sealed class Onboarding(Guid id, Guid organizationId, Guid offerId, Guid applicationId, DateOnly startDate, DateTimeOffset createdAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid OfferId { get; private set; } = offerId;
    public Guid ApplicationId { get; private set; } = applicationId;
    public DateOnly StartDate { get; private set; } = startDate;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public OnboardingStatus Status { get; private set; } = OnboardingStatus.Planned;
    public int Version { get; private set; } = 1;

    public bool CanEditChecklist => Status is OnboardingStatus.Planned or OnboardingStatus.InProgress or OnboardingStatus.Ready;

    public void UpdateChecklist(bool ready)
    {
        if (!CanEditChecklist)
        {
            throw new InvalidOperationException("The onboarding checklist is closed.");
        }

        Status = ready ? OnboardingStatus.Ready : OnboardingStatus.InProgress;
        Version = checked(Version + 1);
    }
}
