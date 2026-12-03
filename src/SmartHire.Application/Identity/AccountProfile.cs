using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;

namespace SmartHire.Application.Identity;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateMyProfileRequest([Required, StringLength(160)] string DisplayName);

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
