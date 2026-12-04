using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Application.Vacancies;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VacancyTemplateReference(Guid Id, [Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record VacancyTemplateDraft(
    [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Required, StringLength(200), RegularExpression(@"[^\x00]+")] string Title,
    [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Location,
    [Required] EmploymentType? EmploymentType,
    [Required] VacancyContentRequest Content);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateVacancyTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] VacancyTemplateDraft Draft);

public sealed record VacancyTemplateSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);
public sealed record VacancyTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, VacancyTemplateDraft Draft);
public enum VacancyTemplateSort { Recent, Oldest, Name, NameDescending }

public interface IVacancyTemplates
{
    Task<Result<PagedResult<VacancyTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, VacancyTemplateSort sort,
        CancellationToken cancellationToken);
    Task<Result<VacancyTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<VacancyTemplateDetail>> CreateAsync(SessionActor actor, VacancyTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<VacancyTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateVacancyTemplateRequest request,
        CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
