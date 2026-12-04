using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateRecruitingCandidateRequest(Guid VacancyId,
    [Required, StringLength(160), RegularExpression(@"[^\x00-\x1F\x7F]+")] string DisplayName,
    [Required, StringLength(254), EmailAddress, RegularExpression(@"[^\x00-\x1F\x7F]+")] string Email);

public sealed record RecruitingCandidateReceipt(Guid Id, Guid VacancyId, string DisplayName, DateTimeOffset CreatedAt);

public interface IStaffApplicationIntake
{
    Task<Result<RecruitingCandidateReceipt>> CreateCandidateAsync(SessionActor actor, CreateRecruitingCandidateRequest request,
        CancellationToken cancellationToken);
    Task<Result<StaffApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key,
        CancellationToken cancellationToken);
}
