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
    public int Version { get; private set; } = 1;
    public Guid? MergedIntoCandidateId { get; private set; }

    public void MergeInto(RecruitingCandidate target)
    {
        if (Id == target.Id || OrganizationId != target.OrganizationId || UserId.HasValue || MergedIntoCandidateId.HasValue
            || target.MergedIntoCandidateId.HasValue)
        {
            throw new InvalidOperationException("The candidate records cannot be merged.");
        }

        Version = checked(Version + 1);
        target.Version = checked(target.Version + 1);
        MergedIntoCandidateId = target.Id;
    }
}
