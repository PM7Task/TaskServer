using SmartHire.Domain.Identity;

namespace SmartHire.Domain.Applications;

public static class DefaultApplicationPipeline
{
    private static readonly PipelineStageDefinition Screening = new(new Guid("247a6d0b-aa14-48fe-9d15-a348bc86ed69"),
        "Screening", ApplicationStage.Screening, null, UserRole.Hr);
    private static readonly PipelineStageDefinition Interview = new(new Guid("47866a0a-7b2f-47d8-9b79-d94bee269da1"),
        "Interview", ApplicationStage.Interview, null, UserRole.Hr);
    private static readonly PipelineStageDefinition Rejected = new(new Guid("f22a932c-ea14-46d6-a759-1fbdd05170c2"),
        "Rejected", ApplicationStage.Rejected, null, null);

    public static PipelineStageDefinition Hired { get; } = new(new Guid("ea45cce7-2839-45b6-8a02-2252479e084d"),
        "Hired", ApplicationStage.Hired, null, null);

    public static IReadOnlyList<PipelineStageDefinition> NextStages(ApplicationStage stage) => stage switch
    {
        ApplicationStage.New => [Screening, Interview, Rejected],
        ApplicationStage.Screening => [Interview, Rejected],
        ApplicationStage.Interview => [Rejected],
        _ => []
    };
}
