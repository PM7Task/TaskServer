namespace SmartHire.Domain.Interviews;

public enum InterviewMode { Online, InPerson }

public sealed class Interview(Guid id, Guid organizationId, Guid applicationId, DateTimeOffset? startAt, DateTimeOffset? endAt,
    InterviewMode mode, string locationOrJoinUrl, DateTimeOffset createdAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid ApplicationId { get; private set; } = applicationId;
    public DateTimeOffset? StartAt { get; private set; } = startAt?.ToUniversalTime();
    public DateTimeOffset? EndAt { get; private set; } = endAt?.ToUniversalTime();
    public InterviewMode Mode { get; private set; } = mode;
    public string LocationOrJoinUrl { get; private set; } = locationOrJoinUrl;
    public InterviewStatus Status { get; private set; } = InterviewStatus.Scheduled;
    public int Version { get; private set; } = 1;
    public int ScheduleVersion { get; private set; } = 1;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt.ToUniversalTime();
    public bool IsActive => Status is InterviewStatus.Scheduled or InterviewStatus.Confirmed;

    public bool CanConfirm(DateTimeOffset now) => Status == InterviewStatus.Scheduled && StartAt > now;
    public bool CanCancel(DateTimeOffset now) => IsActive && (StartAt is null || StartAt > now);
    public bool CanReschedule(DateTimeOffset now) => IsActive && StartAt > now;
    public bool CanRecordOutcome(DateTimeOffset now) => IsActive && EndAt <= now;
    public bool CanEditPlan(DateTimeOffset now) => IsActive && (StartAt is null || StartAt > now);

    public void RevisePlan(DateTimeOffset now)
    {
        if (!CanEditPlan(now))
        {
            throw new InvalidOperationException("This interview plan can no longer be revised.");
        }

        Version = checked(Version + 1);
    }

    public void RecordOutcome(InterviewStatus outcome, DateTimeOffset now)
    {
        if (!CanRecordOutcome(now) || outcome is not (InterviewStatus.Completed or InterviewStatus.NoShow))
        {
            throw new InvalidOperationException("This interview outcome cannot be recorded.");
        }

        Status = outcome;
        Version = checked(Version + 1);
    }

    public void Confirm(DateTimeOffset now)
    {
        if (!CanConfirm(now))
        {
            throw new InvalidOperationException("This interview cannot be confirmed.");
        }

        Status = InterviewStatus.Confirmed;
        Version = checked(Version + 1);
    }

    public void Cancel(DateTimeOffset now)
    {
        if (!CanCancel(now))
        {
            throw new InvalidOperationException("This interview cannot be cancelled.");
        }

        Status = InterviewStatus.Cancelled;
        Version = checked(Version + 1);
    }

    public void Reschedule(DateTimeOffset start, DateTimeOffset end, DateTimeOffset now)
    {
        if (!CanReschedule(now) || start <= now || end <= start || (start == StartAt && end == EndAt))
        {
            throw new InvalidOperationException("This interview cannot be rescheduled.");
        }

        StartAt = start.ToUniversalTime();
        EndAt = end.ToUniversalTime();
        Status = InterviewStatus.Scheduled;
        Version = checked(Version + 1);
        ScheduleVersion = Version;
    }

    public void Book(DateTimeOffset start, DateTimeOffset end)
    {
        if (StartAt.HasValue || Status != InterviewStatus.Scheduled || end <= start)
        {
            throw new InvalidOperationException("This interview cannot be booked.");
        }

        StartAt = start.ToUniversalTime();
        EndAt = end.ToUniversalTime();
        Version = checked(Version + 1);
        ScheduleVersion = Version;
    }

    public static bool IsValidSchedule(DateTimeOffset? start, DateTimeOffset? end, DateTimeOffset now, InterviewMode mode, string location) =>
        (start is null && end is null || start >= now && end > start) && location.Length is > 0 and <= 1000 && !location.Contains('\0')
        && (mode == InterviewMode.InPerson || mode == InterviewMode.Online && Uri.TryCreate(location, UriKind.Absolute, out var url)
            && url.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(url.Host) && string.IsNullOrEmpty(url.UserInfo));
}
