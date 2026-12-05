using SmartHire.Domain.Identity;

namespace SmartHire.Domain.Applications;

public sealed class PipelineTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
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
            throw new InvalidOperationException("The pipeline template is archived.");
        }
    }
}

public sealed record PipelineStageDefinition(Guid Id, string Name, ApplicationStage CanonicalStage, int? SlaHours, UserRole? AssigneeRole);

public sealed record PipelineTransitionDefinition(Guid FromStageId, Guid ToStageId);

public sealed class PipelineDefinition
{
    private PipelineDefinition(PipelineStageDefinition[] stages, PipelineTransitionDefinition[] transitions)
    {
        Stages = Array.AsReadOnly(stages);
        Transitions = Array.AsReadOnly(transitions);
    }

    public IReadOnlyList<PipelineStageDefinition> Stages { get; }
    public IReadOnlyList<PipelineTransitionDefinition> Transitions { get; }

    public static PipelineDefinition? TryCreate(IReadOnlyList<PipelineStageDefinition> stages, IReadOnlyList<PipelineTransitionDefinition> transitions)
    {
        if (stages.Count == 0 || stages.Any(stage => stage is null || stage.Id == Guid.Empty || string.IsNullOrWhiteSpace(stage.Name)
            || stage.Name.Length > 160 || stage.Name.Contains('\0')
            || !Enum.IsDefined(stage.CanonicalStage) || stage.SlaHours is < 1 or > 8760
            || stage.AssigneeRole is not (null or UserRole.Hr or UserRole.HiringManager or UserRole.Interviewer))
            || stages.Select(stage => stage.Id).Distinct().Count() != stages.Count
            || stages[0].CanonicalStage != ApplicationStage.New || stages.Count(stage => stage.CanonicalStage == ApplicationStage.New) != 1)
        {
            return null;
        }

        var byId = stages.ToDictionary(stage => stage.Id);
        if (transitions.Any(edge => edge is null || edge.FromStageId == edge.ToStageId || edge.ToStageId == stages[0].Id
            || !byId.TryGetValue(edge.FromStageId, out var source) || !byId.ContainsKey(edge.ToStageId)
            || source.CanonicalStage is ApplicationStage.Hired or ApplicationStage.Rejected or ApplicationStage.Withdrawn)
            || transitions.Distinct().Count() != transitions.Count)
        {
            return null;
        }

        var outgoing = transitions.ToLookup(edge => edge.FromStageId, edge => edge.ToStageId);
        var pending = new Queue<Guid>();
        var seen = new HashSet<Guid> { stages[0].Id };
        pending.Enqueue(stages[0].Id);
        while (pending.TryDequeue(out var stageId))
        {
            foreach (var target in outgoing[stageId])
            {
                if (seen.Add(target))
                {
                    pending.Enqueue(target);
                }
            }
        }

        return seen.Count == stages.Count
            ? new PipelineDefinition(stages.Select(stage => stage with { Name = stage.Name.Trim() }).ToArray(), transitions.ToArray())
            : null;
    }
}
