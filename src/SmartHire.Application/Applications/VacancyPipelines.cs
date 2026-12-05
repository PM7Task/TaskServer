using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AssignVacancyPipelineRequest([property: JsonRequired][Range(0, int.MaxValue)] int Version, Guid TemplateId,
    [Range(1, int.MaxValue)] int TemplateVersion);

public sealed record VacancyPipelineDetail(Guid VacancyId, int Version, DateTimeOffset? UpdatedAt, PipelineTemplateDetail? Template);

public interface IVacancyPipelines
{
    Task<Result<VacancyPipelineDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<VacancyPipelineDetail>> AssignAsync(SessionActor actor, Guid id, AssignVacancyPipelineRequest request,
        CancellationToken cancellationToken);
}
