namespace SmartHire.Infrastructure.Identity;

public sealed class StoredSession
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public Guid? MembershipId { get; set; }
    public int? MembershipVersion { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class StoredRefreshToken
{
    public required string Hash { get; init; }
    public Guid SessionId { get; init; }
    public DateTimeOffset? ConsumedAt { get; set; }
}

public sealed class StoredSecurityEvent
{
    public Guid Id { get; init; }
    public Guid? UserId { get; init; }
    public Guid? SessionId { get; init; }
    public Guid? OrganizationId { get; init; }
    public Guid? ResourceId { get; init; }
    public required string Code { get; init; }
    public bool Succeeded { get; init; }
    public string? TraceId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}
