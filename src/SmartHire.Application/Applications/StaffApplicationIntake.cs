using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Applications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateRecruitingCandidateRequest
{
    public CreateRecruitingCandidateRequest() { }

    public CreateRecruitingCandidateRequest(Guid vacancyId, string displayName, string email)
    {
        VacancyId = vacancyId;
        DisplayName = displayName;
        Email = email;
    }

    [JsonRequired]
    public Guid VacancyId { get; init; }

    [Required, StringLength(160), RegularExpression(@"[^\x00-\x1F\x7F]+")]
    public string DisplayName { get; init; } = "";

    [Required, StringLength(254), EmailAddress, RegularExpression(@"[^\x00-\x1F\x7F]+")]
    public string Email { get; init; } = "";
}

public sealed record RecruitingCandidateReceipt(Guid Id, Guid VacancyId, string DisplayName, DateTimeOffset CreatedAt);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportRecruitingCandidatesRequest(Guid VacancyId,
    [Required, MinLength(1), MaxLength(100)] ImportRecruitingCandidateRow?[] Rows);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ImportRecruitingCandidateRow(string? DisplayName, string? Email, string? IdempotencyKey, string? PublicationId = null);

public sealed record RecruitingCandidateImportRowResult(int Row, Guid? CandidateId, Guid? ApplicationId, string? ErrorCode);
public sealed record RecruitingCandidateImportResult(int Succeeded, int Failed, RecruitingCandidateImportRowResult[] Rows);

public interface IStaffApplicationIntake
{
    Task<Result<RecruitingCandidateReceipt>> CreateCandidateAsync(SessionActor actor, CreateRecruitingCandidateRequest request,
        CancellationToken cancellationToken);
    Task<Result<StaffApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key,
        CancellationToken cancellationToken);
    Task<Result<RecruitingCandidateImportResult>> ImportAsync(SessionActor actor, ImportRecruitingCandidatesRequest request,
        CancellationToken cancellationToken);
}
