using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Offers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OfferTemplateDraft(
    [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Range(typeof(long), "1", "9223372036854775807")] long CompensationMinor,
    [Required, RegularExpression("^[A-Z]{3}$")] string Currency,
    [Required, StringLength(8000), RegularExpression(@"[^\x00]+")] string Conditions);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateOfferTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] OfferTemplateDraft Draft);

public sealed record OfferTemplateSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);
public sealed record OfferTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, OfferTemplateDraft Draft);
public enum OfferTemplateSort { Recent, Oldest, Name, NameDescending }

public interface IOfferTemplates
{
    Task<Result<PagedResult<OfferTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, OfferTemplateSort sort,
        CancellationToken cancellationToken);
    Task<Result<OfferTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<OfferTemplateDetail>> CreateAsync(SessionActor actor, OfferTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<OfferTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOfferTemplateRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
