namespace SmartHire.Domain.Communications;

public sealed class MessageTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public int Version { get; private set; } = 1;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public DateTimeOffset? ArchivedAt { get; private set; }

    public void Revise(DateTimeOffset now)
    {
        EnsureActive();
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        ArchivedAt = now;
        UpdatedAt = now;
    }

    private void EnsureActive()
    {
        if (ArchivedAt.HasValue)
        {
            throw new InvalidOperationException("The message template is archived.");
        }
    }
}

public sealed class MessageTemplateVersion(Guid organizationId, Guid templateId, int version, string name, string subject,
    string body, DateTimeOffset createdAt, Guid authorMembershipId)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid TemplateId { get; private set; } = templateId;
    public int Version { get; private set; } = version;
    public string Name { get; private set; } = name;
    public string Subject { get; private set; } = subject;
    public string Body { get; private set; } = body;
    public DateTimeOffset CreatedAt { get; private set; } = createdAt;
    public Guid AuthorMembershipId { get; private set; } = authorMembershipId;

    public static bool HasValidPlaceholders(string text)
    {
        var remaining = text.AsSpan();
        while (true)
        {
            var open = remaining.IndexOf("{{", StringComparison.Ordinal);
            var close = remaining.IndexOf("}}", StringComparison.Ordinal);
            if (open < 0 || close < 0 || close < open + 2)
            {
                return open < 0 && close < 0;
            }

            var token = remaining[(open + 2)..close];
            if (token is not ("candidateName" or "vacancyTitle" or "organizationName"))
            {
                return false;
            }

            remaining = remaining[(close + 2)..];
        }
    }
}
