namespace SmartHire.Domain.Onboarding;

public sealed class Onboarding(Guid id, Guid organizationId, Guid offerId, Guid applicationId, DateOnly startDate, DateTimeOffset createdAt)
{
    private readonly List<OnboardingContact> contacts = [];

    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid OfferId { get; private set; } = offerId;
    public Guid ApplicationId { get; private set; } = applicationId;
    public DateOnly StartDate { get; private set; } = startDate;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? NoShowAt { get; private set; }
    public string? NoShowReason { get; private set; }
    public OnboardingStatus Status { get; private set; } = OnboardingStatus.Planned;
    public int Version { get; private set; } = 1;
    public IReadOnlyList<OnboardingContact> Contacts => contacts;

    public bool CanEditChecklist => Status is OnboardingStatus.Planned or OnboardingStatus.InProgress or OnboardingStatus.Ready;
    public bool CanConfirmStart => Status is OnboardingStatus.Planned or OnboardingStatus.Ready;

    public void UpdateChecklist(bool ready)
    {
        if (!CanEditChecklist)
        {
            throw new InvalidOperationException("The onboarding checklist is closed.");
        }

        Status = ready ? OnboardingStatus.Ready : OnboardingStatus.InProgress;
        Version = checked(Version + 1);
    }

    public void UpdateDetails(DateOnly? newStartDate, IReadOnlyList<OnboardingContactDetails>? newContacts)
    {
        if (!CanEditChecklist)
        {
            throw new InvalidOperationException("The onboarding is closed.");
        }

        StartDate = newStartDate ?? StartDate;
        if (newContacts is not null)
        {
            contacts.Clear();
            for (var i = 0; i < newContacts.Count; i++)
            {
                var contact = newContacts[i];
                contacts.Add(new OnboardingContact(Guid.NewGuid(), OrganizationId, Id, i, contact.Name, contact.Email, contact.Phone));
            }
        }

        Version = checked(Version + 1);
    }

    public void RecordNoShow(string reason, DateTimeOffset now)
    {
        if (!CanEditChecklist)
        {
            throw new InvalidOperationException("The onboarding is closed.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        NoShowReason = reason;
        NoShowAt = now >= CreatedAt ? now : CreatedAt;
        Status = OnboardingStatus.NoShow;
        Version = checked(Version + 1);
    }

    public void ConfirmStart(DateTimeOffset now)
    {
        if (!CanConfirmStart || StartDate > DateOnly.FromDateTime(now.UtcDateTime) || now < CreatedAt)
        {
            throw new InvalidOperationException("The onboarding cannot be started.");
        }

        StartedAt = now;
        Status = OnboardingStatus.Started;
        Version = checked(Version + 1);
    }
}
