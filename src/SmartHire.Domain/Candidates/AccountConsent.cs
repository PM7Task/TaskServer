namespace SmartHire.Domain.Candidates;

public sealed class AccountConsent(Guid id, Guid userId, string purpose, string policyVersion, DateTimeOffset grantedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid UserId { get; private set; } = userId;
    public string Purpose { get; private set; } = purpose;
    public string PolicyVersion { get; private set; } = policyVersion;
    public DateTimeOffset GrantedAt { get; private set; } = grantedAt.ToUniversalTime();
    public DateTimeOffset? RevokedAt { get; private set; }

    public void Revoke(DateTimeOffset now)
    {
        if (RevokedAt is null)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(now, GrantedAt);
            RevokedAt = now.ToUniversalTime();
        }
    }
}
