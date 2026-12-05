using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PipelineStageDraft(Guid Id, [Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Required] ApplicationStage? CanonicalStage, [Range(1, 8760)] int? SlaHours, UserRole? AssigneeRole)
{
    public PipelineStageDefinition ToDefinition() => new(Id, Name, CanonicalStage!.Value, SlaHours, AssigneeRole);
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PipelineTemplateDraft([Required, StringLength(160), RegularExpression(@"[^\x00]+")] string Name,
    [Required, MinLength(1), MaxLength(50)] PipelineStageDraft[] Stages,
    [Required, MaxLength(300)] PipelineTransitionDefinition[] Transitions);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdatePipelineTemplateRequest([Range(1, int.MaxValue)] int Version, [Required] PipelineTemplateDraft Draft);

public sealed record PipelineTemplateDetail(Guid Id, int Version, DateTimeOffset CreatedAt, PipelineTemplateDraft Draft);

public sealed record PipelineTemplateSummary(Guid Id, string Name, int Version, DateTimeOffset UpdatedAt);

public interface IPipelineTemplates
{
    Task<Result<PagedResult<PipelineTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, CancellationToken cancellationToken);
    Task<Result<PipelineTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken);
    Task<Result<PipelineTemplateDetail>> CreateAsync(SessionActor actor, PipelineTemplateDraft request, CancellationToken cancellationToken);
    Task<Result<PipelineTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdatePipelineTemplateRequest request, CancellationToken cancellationToken);
    Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken);
}
