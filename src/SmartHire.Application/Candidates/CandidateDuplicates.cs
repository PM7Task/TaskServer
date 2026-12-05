using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Candidates;

public enum DuplicateMatchReason { SameEmail, SamePhone, SameDisplayName }

public sealed record CandidateDuplicateHint(Guid CandidateId, string DisplayName, DuplicateMatchReason[] Reasons);

public interface ICandidateDuplicates
{
    Task<Result<PagedResult<CandidateDuplicateHint>>> FindAsync(SessionActor actor, Guid candidateId, PageRequest page,
        CancellationToken cancellationToken);
}
