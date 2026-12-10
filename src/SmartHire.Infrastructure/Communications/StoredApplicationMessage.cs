using SmartHire.Application.Communications;

namespace SmartHire.Infrastructure.Communications;

internal sealed class StoredApplicationMessage
{
    public Guid Id { get; init; }
    public Guid OrganizationId { get; init; }
    public Guid ApplicationId { get; init; }
    public Guid CandidateUserId { get; init; }
    public Guid? SenderMembershipId { get; init; }
    public Guid? ReplyToId { get; init; }
    public Guid? TemplateId { get; init; }
    public int? TemplateVersion { get; init; }
    public ApplicationMessageDirection Direction { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
