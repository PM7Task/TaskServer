namespace SmartHire.Domain.Candidates;

public sealed record CandidateTag(Guid Id, Guid OrganizationId, Guid CandidateId, string Name, string NormalizedName);

public sealed class CandidateReserveEntry(Guid id, Guid organizationId, Guid candidateId, DateTimeOffset enteredAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid CandidateId { get; private set; } = candidateId;
    public DateTimeOffset EnteredAt { get; private set; } = enteredAt;
    public DateTimeOffset? ExitedAt { get; private set; }

    public void Exit(DateTimeOffset now) => ExitedAt ??= now >= EnteredAt ? now : EnteredAt;
}
