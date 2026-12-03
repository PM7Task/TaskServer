namespace SmartHire.Infrastructure.Identity;

public sealed class UserPreferences
{
    public const string DefaultLocale = "ru";
    public const string DefaultTimeZone = "Etc/UTC";

    public Guid UserId { get; init; }
    public string Locale { get; set; } = DefaultLocale;
    public string TimeZone { get; set; } = DefaultTimeZone;
    public bool PushEnabled { get; set; }
    public bool EmailEnabled { get; set; }
}
