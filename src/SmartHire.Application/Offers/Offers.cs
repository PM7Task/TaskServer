using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Offers;

namespace SmartHire.Application.Offers;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OfferTemplateReference(Guid Id, [Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OfferTermsRequest([Range(typeof(long), "1", "9223372036854775807")] long CompensationMinor,
    [Required, RegularExpression("^[A-Z]{3}$")] string Currency,
    [Required, StringLength(8000), RegularExpression(@"[^\x00]+")] string Conditions);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateOfferRequest(Guid ApplicationId, DateOnly StartDate, DateTimeOffset? ExpiresAt = null,
    OfferTemplateReference? Template = null, OfferTermsRequest? Terms = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateOfferRequest([Range(1, int.MaxValue)] int Version, DateOnly StartDate, DateTimeOffset? ExpiresAt = null,
    OfferTermsRequest? Terms = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OfferApprovalRequest([Range(1, int.MaxValue)] int Version);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RejectOfferApprovalRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WithdrawOfferRequest([Range(1, int.MaxValue)] int Version,
    [Required, StringLength(1000), RegularExpression(@"[^\x00]+")] string Reason);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record OfferResponseRequest([Range(1, int.MaxValue)] int Version, [Required] OfferDecision? Decision,
    [StringLength(1000), RegularExpression(@"[^\x00]+")] string? Reason = null);

public sealed record OfferResponseReceipt(Guid OfferId, int Version, int Revision, OfferStatus Status, DateTimeOffset RespondedAt,
    string? Reason, Guid? OnboardingId);
public sealed record OfferResponseDetail(OfferDecision Decision, DateTimeOffset RespondedAt, string? Reason);

public sealed record OfferApprovalDetail(int Version, int Revision, OfferApprovalAction Action, Guid AuthorMembershipId, DateTimeOffset OccurredAt,
    string? Reason);

public sealed record StaffOfferDetail(Guid Id, Guid ApplicationId, int Version, int Revision, OfferStatus Status,
    long CompensationMinor, string Currency, string Conditions, DateOnly StartDate, DateTimeOffset? ExpiresAt,
    string[] AllowedActions, OfferTemplateReference? Template, OfferApprovalDetail? LastApproval = null, DateTimeOffset? SentAt = null,
    OfferResponseDetail? Response = null, string? WithdrawalReason = null);

public sealed record CandidateOfferDetail(Guid Id, Guid ApplicationId, int Version, int Revision, OfferStatus Status,
    long CompensationMinor, string Currency, string Conditions, DateOnly StartDate, DateTimeOffset? ExpiresAt,
    DateTimeOffset SentAt, string[] AllowedActions);

public sealed record OfferRevisionDetail(int Revision, long CompensationMinor, string Currency, string Conditions, DateOnly StartDate,
    DateTimeOffset? ExpiresAt, DateTimeOffset CreatedAt, Guid AuthorMembershipId, OfferTemplateReference? Template, OfferApprovalDetail[] Approvals,
    DateTimeOffset? SentAt = null);

public sealed record OfferQuery(PageRequest Page, Guid? ApplicationId, OfferStatus? Status, bool OldestFirst);

public interface IOffers
{
    Task<Result<PagedResult<StaffOfferDetail>>> ListAsync(SessionActor actor, OfferQuery query, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<OfferRevisionDetail>>> ReadVersionsAsync(SessionActor actor, Guid id, PageRequest page, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> CreateAsync(SessionActor actor, CreateOfferRequest request, Guid key, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOfferRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> SubmitAsync(SessionActor actor, Guid id, OfferApprovalRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> ApproveAsync(SessionActor actor, Guid id, OfferApprovalRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> RejectApprovalAsync(SessionActor actor, Guid id, RejectOfferApprovalRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> SendAsync(SessionActor actor, Guid id, OfferApprovalRequest request, CancellationToken cancellationToken);
    Task<Result<PagedResult<CandidateOfferDetail>>> ListCandidateAsync(SessionActor actor, OfferQuery query, CancellationToken cancellationToken);
    Task<Result<CandidateOfferDetail>> GetCandidateAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<OfferResponseReceipt>> RespondAsync(SessionActor actor, Guid id, OfferResponseRequest request, Guid key,
        CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> ReviseAsync(SessionActor actor, Guid id, UpdateOfferRequest request, CancellationToken cancellationToken);
    Task<Result<StaffOfferDetail>> WithdrawAsync(SessionActor actor, Guid id, WithdrawOfferRequest request, CancellationToken cancellationToken);
}
