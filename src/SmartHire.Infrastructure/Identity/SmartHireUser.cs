using Microsoft.AspNetCore.Identity;

namespace SmartHire.Infrastructure.Identity;

public sealed class SmartHireUser : IdentityUser<Guid>
{
    public const int MaxDisplayNameLength = 160;

    public string DisplayName { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public bool IsCandidate { get; set; }
}
