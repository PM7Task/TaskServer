using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Communications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MessageTemplateDraft(
    [Required, StringLength(160), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Name,
    [Required, StringLength(250), RegularExpression(@"[^\p{Cc}\p{Zl}\p{Zp}]+")] string Subject,
    [Required, StringLength(8000), RegularExpression(@"[^\x00]+")] string Body);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateMessageTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] MessageTemplateDraft Draft);

public sealed record MessageTemplateSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);
public sealed record MessageTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, MessageTemplateDraft Draft);

public interface IMessageTemplates
{
    Task<Result<PagedResult<MessageTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, bool oldestFirst,
        CancellationToken cancellationToken);
    Task<Result<MessageTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<MessageTemplateDetail>> CreateAsync(SessionActor actor, MessageTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<MessageTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateMessageTemplateRequest request,
        CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
