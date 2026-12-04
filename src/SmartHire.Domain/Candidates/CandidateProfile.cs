namespace SmartHire.Domain.Candidates;

public sealed class CandidateProfile(Guid userId)
{
    public Guid UserId { get; private set; } = userId;
    public string? Phone { get; private set; }
    public string? ResumeTitle { get; private set; }
    public DateTimeOffset? ResumeUpdatedAt { get; private set; }

    public void Update(string? phone, string? resumeTitle, DateTimeOffset now)
    {
        Phone = phone;
        var title = string.IsNullOrWhiteSpace(resumeTitle) ? null : resumeTitle.Trim();
        if (!string.Equals(ResumeTitle, title, StringComparison.Ordinal))
        {
            ResumeTitle = title;
            ResumeUpdatedAt = title is null ? null : now.ToUniversalTime();
        }
    }
}
