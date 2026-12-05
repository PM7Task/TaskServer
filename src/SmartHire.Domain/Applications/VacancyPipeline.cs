using SmartHire.Domain.Identity;

namespace SmartHire.Domain.Applications;

public sealed record PipelineEntry(Guid TemplateId, int TemplateVersion, Guid StageId, int? SlaHours = null, UserRole? AssigneeRole = null);

public sealed class VacancyPipeline(Guid organizationId, Guid vacancyId, Guid templateId, int templateVersion, DateTimeOffset updatedAt)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid VacancyId { get; private set; } = vacancyId;
    public Guid TemplateId { get; private set; } = templateId;
    public int TemplateVersion { get; private set; } = templateVersion;
    public int Version { get; private set; } = 1;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;

    public void Assign(Guid id, int revision, DateTimeOffset now)
    {
        TemplateId = id;
        TemplateVersion = revision;
        Version = checked(Version + 1);
        UpdatedAt = now;
    }
}
