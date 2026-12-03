using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AccountProfile(
    SmartHireDbContext database,
    UserManager<SmartHireUser> users,
    AuthPersistence persistence,
    IAccountQueries queries) : IAccountProfile
{
    private static readonly MyPreferences DefaultPreferences = new(UserPreferences.DefaultLocale, UserPreferences.DefaultTimeZone, false, false);

    public async Task<Result<MyAccount>> UpdateAsync(SessionActor actor, UpdateMyProfileRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var account = await persistence.LockUserAsync(actor.UserId, cancellationToken);
        if (account is null)
        {
            return new Result<MyAccount>.Failure("unauthenticated");
        }

        var displayName = request.DisplayName.Trim();
        if (!string.Equals(account.DisplayName, displayName, StringComparison.Ordinal))
        {
            account.DisplayName = displayName;
            if (!(await users.UpdateAsync(account)).Succeeded)
            {
                return new Result<MyAccount>.Failure("profile_update_failed");
            }

            await persistence.RecordAsync("profile_updated", true, cancellationToken, actor.UserId, actor.SessionId);
        }

        var profile = await queries.GetMeAsync(actor, cancellationToken);
        if (profile is null)
        {
            return new Result<MyAccount>.Failure("unauthenticated");
        }

        await transaction.CommitAsync(cancellationToken);
        return new Result<MyAccount>.Success(profile);
    }

    public async Task<MyPreferences> GetPreferencesAsync(SessionActor actor, CancellationToken cancellationToken) =>
        await database.UserPreferences.Where(row => row.UserId == actor.UserId)
            .Select(row => new MyPreferences(row.Locale, row.TimeZone, row.PushEnabled, row.EmailEnabled))
            .SingleOrDefaultAsync(cancellationToken) ?? DefaultPreferences;

    public async Task<Result<MyPreferences>> UpdatePreferencesAsync(SessionActor actor, UpdateMyPreferencesRequest request,
        CancellationToken cancellationToken)
    {
        var locale = request.Locale?.Trim().ToLowerInvariant();
        if (locale is not (null or "ru" or "kk" or "en"))
        {
            return new Result<MyPreferences>.Failure("invalid_locale");
        }

        var timeZone = request.TimeZone?.Trim();
        if (timeZone is not null && !TimeZoneInfo.TryConvertIanaIdToWindowsId(timeZone, out _))
        {
            return new Result<MyPreferences>.Failure("invalid_time_zone");
        }

        if (locale is null && timeZone is null && request.PushEnabled is null && request.EmailEnabled is null)
        {
            return new Result<MyPreferences>.Failure("empty_preferences");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await persistence.LockUserAsync(actor.UserId, cancellationToken) is null)
        {
            return new Result<MyPreferences>.Failure("unauthenticated");
        }

        var current = await database.UserPreferences.SingleOrDefaultAsync(row => row.UserId == actor.UserId, cancellationToken);
        if (current is null)
        {
            current = new UserPreferences { UserId = actor.UserId };
            database.UserPreferences.Add(current);
        }

        current.Locale = locale ?? current.Locale;
        current.TimeZone = timeZone ?? current.TimeZone;
        current.PushEnabled = request.PushEnabled ?? current.PushEnabled;
        current.EmailEnabled = request.EmailEnabled ?? current.EmailEnabled;
        await persistence.RecordAsync("preferences_updated", true, cancellationToken, actor.UserId, actor.SessionId);
        await transaction.CommitAsync(cancellationToken);

        return new Result<MyPreferences>.Success(new MyPreferences(current.Locale, current.TimeZone, current.PushEnabled, current.EmailEnabled));
    }
}
