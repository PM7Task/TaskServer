using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Candidates;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Candidates;

internal sealed class CandidateMerge(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : ICandidateMerge
{
    public async Task<Result<CandidateMergeReceipt>> MergeAsync(SessionActor actor, MergeCandidatesRequest request, CancellationToken cancellationToken)
    {
        if (!actor.CanReadCandidates())
        {
            return Failure("forbidden");
        }

        if (request.SourceId == Guid.Empty || request.TargetId == Guid.Empty || request.SourceId == request.TargetId)
        {
            return Failure("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        var vacancies = database.VacanciesVisibleTo(actor);
        var visibleApplications = database.ApplicationsForVacancies(vacancies);
        var visible = await database.CandidatesInScope(actor, vacancies, visibleApplications).AsTracking()
            .Where(row => row.Id == request.SourceId || row.Id == request.TargetId).ToArrayAsync(cancellationToken);
        if (visible.Length != 2)
        {
            return Failure("not_found");
        }

        var source = visible.Single(row => row.Id == request.SourceId);
        var target = visible.Single(row => row.Id == request.TargetId);
        var applications = database.Set<CandidateApplication>().Where(row => row.OrganizationId == organization
            && (row.CandidateId == source.Id || row.CandidateId == target.Id));
        if (await applications.AnyAsync(row => !visibleApplications.Any(application => application.Id == row.Id), cancellationToken)
            || !await IsVisibleIntakeAsync(vacancies, source.IntakeVacancyId, cancellationToken)
            || !await IsVisibleIntakeAsync(vacancies, target.IntakeVacancyId, cancellationToken))
        {
            return Failure("not_found");
        }

        if (source.Version != request.SourceVersion || target.Version != request.TargetVersion)
        {
            return Failure("version_conflict");
        }

        if (source.UserId.HasValue || !await CanAssignToAccountAsync(source, target, cancellationToken))
        {
            return Failure("merge_identity_conflict");
        }

        var active = applications.Where(row => row.CanonicalStage != ApplicationStage.Hired
            && row.CanonicalStage != ApplicationStage.Rejected && row.CanonicalStage != ApplicationStage.Withdrawn);
        if (await active.AnyAsync(row => row.CandidateId == source.Id && active.Any(other => other.CandidateId == target.Id
            && other.VacancyId == row.VacancyId), cancellationToken))
        {
            return Failure("merge_application_conflict");
        }

        var now = clock.SubmissionTime();
        var moving = await applications.Where(row => row.CandidateId == source.Id).ToArrayAsync(cancellationToken);
        foreach (var application in moving)
        {
            application.ReassignCandidate(target.Id, now);
            database.Add(new StoredApplicationEvent(application.Id, application.Version, application.StageId,
                application.CanonicalStage, "candidate_merged", application.UpdatedAt));
        }

        await CarryClassificationAsync(organization, source.Id, target.Id, now, cancellationToken);
        source.MergeInto(target);
        var merge = new StoredCandidateMerge(Guid.NewGuid(), organization, source.Id, target.Id, actor.MembershipId!.Value,
            request.Reason.Trim(), moving.Length, now);
        database.Add(merge);
        try
        {
            await audit.RecordAsync("candidates_merged", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return new Result<CandidateMergeReceipt>.Success(new(merge.Id, source.Id, target.Id, target.Version, moving.Length, now));
    }

    private async Task<bool> CanAssignToAccountAsync(RecruitingCandidate source, RecruitingCandidate target, CancellationToken cancellationToken)
    {
        if (target.UserId is not Guid targetUser)
        {
            return true;
        }

        var email = await database.Users.Where(row => row.Id == targetUser && row.EmailConfirmed).Select(row => row.Email)
            .SingleOrDefaultAsync(cancellationToken);
        return email is not null && string.Equals(email.Trim(), source.Email, StringComparison.OrdinalIgnoreCase);
    }

    private async Task CarryClassificationAsync(Guid organization, Guid source, Guid target, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var tags = database.Set<CandidateTag>().AsNoTracking().Where(row => row.OrganizationId == organization);
        var newTags = await tags.Where(row => row.CandidateId == source && !tags.Any(existing => existing.CandidateId == target
            && existing.NormalizedName == row.NormalizedName)).ToArrayAsync(cancellationToken);
        database.AddRange(newTags.Select(row => new CandidateTag(Guid.NewGuid(), organization, target, row.Name, row.NormalizedName)));

        var open = database.Set<CandidateReserveEntry>().Where(row => row.OrganizationId == organization && row.ExitedAt == null);
        var active = await open.SingleOrDefaultAsync(row => row.CandidateId == source, cancellationToken);
        if (active is not null)
        {
            active.Exit(now);
            if (!await open.AnyAsync(row => row.CandidateId == target, cancellationToken))
            {
                database.Add(new CandidateReserveEntry(Guid.NewGuid(), organization, target, now));
            }
        }
    }

    private static Task<bool> IsVisibleIntakeAsync(IQueryable<Domain.Vacancies.Vacancy> vacancies, Guid? intakeId,
        CancellationToken cancellationToken) => intakeId is not Guid vacancyId ? Task.FromResult(true)
            : vacancies.AnyAsync(row => row.Id == vacancyId, cancellationToken);

    private static Result<CandidateMergeReceipt> Failure(string code) => new Result<CandidateMergeReceipt>.Failure(code);
}
