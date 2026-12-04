using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;

namespace SmartHire.Application.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateMyProfileRequest([StringLength(160)] string? DisplayName, CandidateProfileUpdate? CandidateProfile = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CandidateProfileUpdate(
    [property: JsonRequired][RegularExpression("^[+][1-9][0-9]{7,14}$")] string? Phone,
    [property: JsonRequired][StringLength(160)] string? ResumeTitle);

public sealed record CandidateProfileSummary(string? Phone, string? ResumeTitle, DateTimeOffset? ResumeUpdatedAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateMyPreferencesRequest(
    [StringLength(16)] string? Locale = null,
    [StringLength(64)] string? TimeZone = null,
    bool? PushEnabled = null,
    bool? EmailEnabled = null);

public sealed record MyPreferences(string Locale, string TimeZone, bool PushEnabled, bool EmailEnabled);

public interface IAccountProfile
{
    Task<Result<MyAccount>> UpdateAsync(SessionActor actor, UpdateMyProfileRequest request, CancellationToken cancellationToken);
    Task<MyPreferences> GetPreferencesAsync(SessionActor actor, CancellationToken cancellationToken);
    Task<Result<MyPreferences>> UpdatePreferencesAsync(SessionActor actor, UpdateMyPreferencesRequest request,
        CancellationToken cancellationToken);
}
