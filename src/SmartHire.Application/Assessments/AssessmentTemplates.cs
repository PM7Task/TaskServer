using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;

namespace SmartHire.Application.Assessments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentOption(Guid Id, [Required, StringLength(300), RegularExpression(@"[^\x00]+")] string Text);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentQuestion(Guid Id, [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Prompt,
    [Required] AssessmentQuestionType? Type, bool Required, [MaxLength(12)] AssessmentOption[]? Options = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentCriterion(Guid Id, [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Range(1, 100)] int MaxScore);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentTemplateContent(
    [Required, StringLength(4000), RegularExpression(@"[^\x00]+")] string Instructions,
    [Required, MinLength(1), MaxLength(30)] AssessmentQuestion[] Questions,
    [Required, MinLength(1), MaxLength(30)] AssessmentCriterion[] Criteria);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssessmentTemplateDraft([Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Required] AssessmentType? Type, [Required] AssessmentTemplateContent Content);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateAssessmentTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] AssessmentTemplateDraft Draft);

public sealed record AssessmentTemplateSummary(Guid Id, string Name, AssessmentType Type, int Version, DateTimeOffset UpdatedAt);
public sealed record AssessmentTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, AssessmentTemplateDraft Draft);
public enum AssessmentTemplateSort { Recent, Oldest, Name, NameDescending }

public interface IAssessmentTemplates
{
    Task<Result<PagedResult<AssessmentTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search,
        AssessmentTemplateSort sort, AssessmentType? type, CancellationToken cancellationToken);
    Task<Result<AssessmentTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<AssessmentTemplateDetail>> CreateAsync(SessionActor actor, AssessmentTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<AssessmentTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateAssessmentTemplateRequest request,
        CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
