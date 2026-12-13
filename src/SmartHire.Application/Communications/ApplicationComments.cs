using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Communications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateApplicationCommentRequest(
    [Required, StringLength(4000), RegularExpression(@"[^\x00]+")] string Body,
    [MaxLength(10)] Guid[]? MentionMembershipIds);

public sealed record ApplicationComment(Guid Id, Guid ApplicationId, Guid AuthorMembershipId, string Body,
    IReadOnlyList<Guid> MentionMembershipIds, DateTimeOffset CreatedAt);

public interface IApplicationComments
{
    Task<Result<PagedResult<ApplicationComment>>> ListAsync(SessionActor actor, Guid applicationId, CommunicationQuery query,
        CancellationToken cancellationToken);
    Task<Result<ApplicationComment>> CreateAsync(SessionActor actor, Guid applicationId, CreateApplicationCommentRequest request,
        CancellationToken cancellationToken);
}
