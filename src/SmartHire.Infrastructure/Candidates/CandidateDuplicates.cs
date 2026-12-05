using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal sealed class CandidateDuplicates(SmartHireDbContext database) : ICandidateDuplicates
{
    public async Task<Result<PagedResult<CandidateDuplicateHint>>> FindAsync(SessionActor actor, Guid candidateId, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadCandidates())
        {
            return new Result<PagedResult<CandidateDuplicateHint>>.Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        var visible = database.CandidatesInScope(actor, vacancies, database.ApplicationsForVacancies(vacancies));
        if (!await visible.AnyAsync(row => row.Id == candidateId, cancellationToken))
        {
            return new Result<PagedResult<CandidateDuplicateHint>>.Failure("not_found");
        }

        var contacts = from candidate in visible
                       join user in database.Users.AsNoTracking() on candidate.UserId equals (Guid?)user.Id into users
                       from account in users.DefaultIfEmpty()
                       join details in database.CandidateProfiles.AsNoTracking() on candidate.UserId equals (Guid?)details.UserId into profiles
                       from profile in profiles.DefaultIfEmpty()
                       select new
                       {
                           candidate.Id,
                           Name = account == null ? candidate.DisplayName : account.DisplayName,
                           Email = account == null ? candidate.Email : account.Email,
                           Phone = profile == null ? null : profile.Phone
                       };
        var evidence = from subject in contacts
                       where subject.Id == candidateId
                       from other in contacts
                       where other.Id != subject.Id
                       select new
                       {
                           other.Id,
                           DisplayName = other.Name,
                           Email = subject.Email != null && subject.Email.Trim() != "" && other.Email != null
                               && EF.Functions.ILike(other.Email.Trim(), subject.Email.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_"), "\\"),
                           Phone = subject.Phone != null && subject.Phone != "" && subject.Phone == other.Phone,
                           Name = subject.Name.Trim() != "" && EF.Functions.ILike(other.Name.Trim(),
                               subject.Name.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_"), "\\")
                       };
        var matches = evidence.Where(row => row.Email || row.Phone || row.Name).OrderByDescending(row => (row.Email ? 1 : 0) + (row.Phone ? 1 : 0))
            .ThenByDescending(row => row.Name).ThenBy(row => row.DisplayName).ThenBy(row => row.Id);
        var result = await DatabasePaging.ReadAsync(matches, page, cancellationToken);
        return new Result<PagedResult<CandidateDuplicateHint>>.Success(new(result.Items
            .Select(row => new CandidateDuplicateHint(row.Id, row.DisplayName, Reasons(row.Email, row.Phone, row.Name))).ToArray(),
            result.Page, result.PageSize, result.Total));
    }

    private static DuplicateMatchReason[] Reasons(bool email, bool phone, bool name)
    {
        var reasons = new List<DuplicateMatchReason>(3);
        if (email)
        {
            reasons.Add(DuplicateMatchReason.SameEmail);
        }

        if (phone)
        {
            reasons.Add(DuplicateMatchReason.SamePhone);
        }

        if (name)
        {
            reasons.Add(DuplicateMatchReason.SameDisplayName);
        }

        return reasons.ToArray();
    }
}
