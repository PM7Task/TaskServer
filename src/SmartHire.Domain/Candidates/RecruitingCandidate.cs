namespace SmartHire.Domain.Candidates;

public sealed class RecruitingCandidate(Guid organizationId, Guid id, Guid? userId, Guid? intakeVacancyId, string displayName,
    string? email, DateTimeOffset createdAt)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid Id { get; private set; } = id;
    public Guid? UserId { get; private set; } = userId;
    public Guid? IntakeVacancyId { get; private set; } = intakeVacancyId;
    public string DisplayName { get; private set; } = displayName;
    public string? Email { get; private set; } = email;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
}
