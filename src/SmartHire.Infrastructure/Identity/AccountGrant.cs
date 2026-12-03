namespace SmartHire.Infrastructure.Identity;

public sealed class AccountGrant
{
    public Guid Id { get; init; }
    public required string Hash { get; init; }
    public required string Kind { get; init; }
    public Guid? UserId { get; init; }
    public Guid? OrganizationId { get; init; }
    public SmartHire.Domain.Identity.UserRole? Role { get; init; }
    public string? Email { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
    public DateTimeOffset? ConsumedAt { get; set; }
}
