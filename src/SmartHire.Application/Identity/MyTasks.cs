using System.Text.Json.Serialization;
using SmartHire.Application.Common;

namespace SmartHire.Application.Identity;

public enum MyTaskKind
{
    CompleteResume,
    SubmitVacancy,
    PublishVacancy,
    ReviewApplication,
    ApproveVacancy,
    DecideApplication,
    PrepareInterview,
    CreateDepartment,
    FollowUpMessage
}

public sealed record MyTask(string Id, MyTaskKind Kind, string EntityType, Guid? EntityId, DateTimeOffset? DueAt,
    DateTimeOffset UpdatedAt, bool Overdue)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MessageId { get; init; }
}

public interface IMyTasks
{
    Task<Result<PagedResult<MyTask>>> ListAsync(SessionActor actor, PageRequest page, bool overdueOnly, CancellationToken cancellationToken);
}
