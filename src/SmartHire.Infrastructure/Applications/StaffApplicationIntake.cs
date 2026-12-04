using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class StaffApplicationIntake(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IStaffApplicationIntake
{
    public Task<Result<RecruitingCandidateReceipt>> CreateCandidateAsync(SessionActor actor, CreateRecruitingCandidateRequest request,
        CancellationToken cancellationToken) => WriteAsync<RecruitingCandidateReceipt>(actor, request.VacancyId, async vacancy =>
    {
        if (!IsOpen(vacancy))
        {
            return new Result<RecruitingCandidateReceipt>.Failure("invalid_transition");
        }

        var email = request.Email.Trim().ToLowerInvariant();
        var name = request.DisplayName.Trim();
        var existing = await database.Set<RecruitingCandidate>().AsNoTracking().SingleOrDefaultAsync(row =>
            row.OrganizationId == vacancy.OrganizationId && row.IntakeVacancyId == vacancy.Id && row.Email == email, cancellationToken);
        if (existing is not null)
        {
            return string.Equals(existing.DisplayName, name, StringComparison.Ordinal)
                ? CandidateResult(existing, vacancy.Id)
                : new Result<RecruitingCandidateReceipt>.Failure("candidate_exists");
        }

        var row = new RecruitingCandidate(vacancy.OrganizationId, Guid.NewGuid(), null, vacancy.Id, name, email,
            clock.SubmissionTime());
        database.Add(row);
        audit.AddEvent("candidate_created_by_hr", true, actor.UserId, actor.SessionId, vacancy.OrganizationId);
        return CandidateResult(row, vacancy.Id);
    }, cancellationToken);

    public Task<Result<StaffApplicationDetail>> ApplyAsync(SessionActor actor, ApplyForVacancyRequest request, Guid key,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return Failure("forbidden");
        }

        if (key == Guid.Empty || request.CandidateId is not Guid candidateId || candidateId == Guid.Empty)
        {
            return Failure("invalid_input");
        }

        return WriteAsync<StaffApplicationDetail>(actor, request.VacancyId, async vacancy =>
        {
            var candidate = await database.Set<RecruitingCandidate>().AsNoTracking().SingleOrDefaultAsync(row => row.Id == candidateId
                && row.OrganizationId == vacancy.OrganizationId && row.IntakeVacancyId == vacancy.Id, cancellationToken);
            if (candidate is null)
            {
                return new Result<StaffApplicationDetail>.Failure("not_found");
            }

            var now = clock.SubmissionTime();
            var original = await database.FindSubmissionAsync(vacancy.OrganizationId, actor.UserId, key, now, cancellationToken);
            if (original is not null)
            {
                return original.MatchesSubmission(request, candidateId) ? Submitted(original, candidate.DisplayName)
                    : new Result<StaffApplicationDetail>.Failure("idempotency_conflict");
            }

            if (!IsOpen(vacancy))
            {
                return new Result<StaffApplicationDetail>.Failure("invalid_transition");
            }

            if (!await database.IsValidPublicationAsync(vacancy, request.PublicationId, cancellationToken))
            {
                return new Result<StaffApplicationDetail>.Failure("invalid_publication");
            }

            if (await database.HasActiveApplicationAsync(vacancy.OrganizationId, candidateId, vacancy.Id, cancellationToken))
            {
                return new Result<StaffApplicationDetail>.Failure("application_exists");
            }

            var created = database.AddSubmission(vacancy, candidateId, actor.UserId, request.PublicationId, key, now);
            audit.AddEvent("application_created_by_hr", true, actor.UserId, actor.SessionId, vacancy.OrganizationId);
            return Submitted(created, candidate.DisplayName);
        }, cancellationToken);
    }

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, Guid vacancyId, Func<Vacancy, Task<Result<T>>> operation,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return new Result<T>.Failure("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(actor.OrganizationId!.Value, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<T>.Failure("forbidden");
        }

        var vacancy = await database.VacanciesVisibleTo(actor).AsNoTracking().SingleOrDefaultAsync(row => row.Id == vacancyId, cancellationToken);
        if (vacancy is null)
        {
            return new Result<T>.Failure("not_found");
        }

        var result = await operation(vacancy);
        if (result is Result<T>.Success)
        {
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    private static bool IsOpen(Vacancy vacancy) => vacancy.Status == VacancyStatus.Published && vacancy.ApprovedAt.HasValue && vacancy.PublishedAt.HasValue;

    private static Result<RecruitingCandidateReceipt> CandidateResult(RecruitingCandidate row, Guid vacancyId) =>
        new Result<RecruitingCandidateReceipt>.Success(new(row.Id, vacancyId, row.DisplayName, row.CreatedAt));

    private static Task<Result<StaffApplicationDetail>> Failure(string code) =>
        Task.FromResult<Result<StaffApplicationDetail>>(new Result<StaffApplicationDetail>.Failure(code));

    private static Result<StaffApplicationDetail> Submitted(CandidateApplication row, string name) =>
        new Result<StaffApplicationDetail>.Success(new(row.Id, row.VacancyId, row.VacancyTitle, row.CandidateId, name, row.PublicationId,
            CandidateApplication.InitialStageId, ApplicationStage.New, null, 1, row.CreatedAt, row.CreatedAt, []));
}
