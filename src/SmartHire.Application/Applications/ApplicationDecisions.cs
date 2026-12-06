using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplicationDecisionRequest([Required] ApplicationDecision? Decision, [Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason, Guid? StageId = null);

public sealed record ApplicationDecisionReceipt(Guid ApplicationId, ApplicationDecision Decision, int Version, Guid StageId,
    ApplicationStage CanonicalStage, DateTimeOffset OccurredAt);

public interface IApplicationDecisions
{
    Task<Result<ApplicationDecisionReceipt>> DecideAsync(SessionActor actor, Guid id, ApplicationDecisionRequest request,
        CancellationToken cancellationToken);
}
