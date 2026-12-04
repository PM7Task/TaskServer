using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;

namespace SmartHire.Application.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GrantConsentRequest(
    [Required, RegularExpression("^[a-z][a-z0-9_-]{0,63}$")] string Purpose,
    [Required, RegularExpression("^[A-Za-z0-9][A-Za-z0-9._-]{0,31}$")] string PolicyVersion);

public sealed record ConsentSummary(Guid Id, string Purpose, string PolicyVersion, DateTimeOffset GrantedAt, DateTimeOffset? RevokedAt);

public sealed record ConsentGrant(ConsentSummary Consent, bool Created);

public sealed class ConsentPolicy(IReadOnlyDictionary<string, string> versions)
{
    public bool IsCurrent(string purpose, string version) =>
        versions.TryGetValue(purpose, out var current) && string.Equals(current, version, StringComparison.Ordinal);
}

public interface IAccountConsents
{
    Task<PagedResult<ConsentSummary>> ListAsync(Guid userId, PageRequest page, CancellationToken cancellationToken);
    Task<Result<ConsentGrant>> GrantAsync(SessionActor actor, GrantConsentRequest request, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
}
