using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TransferApplicationRequest(Guid TargetVacancyId, [Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

public sealed record ApplicationTransferReceipt(Guid TransferId, Guid SourceApplicationId, int SourceVersion, Guid TargetApplicationId,
    Guid TargetVacancyId, int TargetVersion, DateTimeOffset OccurredAt);

public interface IApplicationTransfers
{
    Task<Result<ApplicationTransferReceipt>> TransferAsync(SessionActor actor, Guid id, TransferApplicationRequest request,
        CancellationToken cancellationToken);
}
