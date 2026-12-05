using SmartHire.Domain.Applications;

namespace SmartHire.Domain.Candidates;

public sealed record CandidateSegmentCriteria(string? Search, Guid? VacancyId, ApplicationStage? Stage, bool? LinkedAccount, string? Tag, bool? InReserve);

public sealed class CandidateSegment
{
    private CandidateSegment() { }

    public CandidateSegment(Guid id, Guid organizationId, Guid membershipId, string name, CandidateSegmentCriteria criteria, DateTimeOffset now)
    {
        Id = id;
        OrganizationId = organizationId;
        MembershipId = membershipId;
        Version = 1;
        SetValues(name, criteria, now);
    }

    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid MembershipId { get; private set; }
    public string Name { get; private set; } = "";
    public int Version { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string? Search { get; private set; }
    public Guid? VacancyId { get; private set; }
    public ApplicationStage? Stage { get; private set; }
    public bool? LinkedAccount { get; private set; }
    public string? Tag { get; private set; }
    public bool? InReserve { get; private set; }

    public void Revise(string name, CandidateSegmentCriteria criteria, DateTimeOffset now)
    {
        Version = checked(Version + 1);
        SetValues(name, criteria, now);
    }

    private void SetValues(string name, CandidateSegmentCriteria criteria, DateTimeOffset now)
    {
        Name = name.Trim();
        Search = criteria.Search?.Trim();
        VacancyId = criteria.VacancyId;
        Stage = criteria.Stage;
        LinkedAccount = criteria.LinkedAccount;
        Tag = criteria.Tag?.Trim();
        InReserve = criteria.InReserve;
        UpdatedAt = now;
    }
}
