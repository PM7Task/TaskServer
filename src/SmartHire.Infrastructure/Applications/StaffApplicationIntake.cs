using System.ComponentModel.DataAnnotations;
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
        var existing = await FindCandidateAsync(vacancy, email, cancellationToken);
        if (existing is not null)
        {
            if (existing.MergedIntoCandidateId.HasValue)
            {
                return new Result<RecruitingCandidateReceipt>.Failure("candidate_merged");
            }

            return string.Equals(existing.DisplayName, name, StringComparison.Ordinal)
                ? CandidateResult(existing, vacancy.Id)
                : new Result<RecruitingCandidateReceipt>.Failure("candidate_exists");
        }

        var row = AddCandidate(actor, vacancy, name, email, clock.SubmissionTime());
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
                return original.MatchesSubmission(request, candidateId) ? Submitted(original.Application, candidateId, candidate.DisplayName)
                    : new Result<StaffApplicationDetail>.Failure("idempotency_conflict");
            }

            if (candidate.MergedIntoCandidateId.HasValue)
            {
                return new Result<StaffApplicationDetail>.Failure("candidate_merged");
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

            var created = await database.AddSubmissionAsync(vacancy, candidateId, actor.UserId, request.PublicationId, key, now, cancellationToken);
            audit.AddEvent("application_created_by_hr", true, actor.UserId, actor.SessionId, vacancy.OrganizationId);
            return Submitted(created, candidateId, candidate.DisplayName);
        }, cancellationToken);
    }

    public async Task<Result<RecruitingCandidateImportResult>> ImportAsync(SessionActor actor, ImportRecruitingCandidatesRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies() || actor.Role != UserRole.Hr)
        {
            return new Result<RecruitingCandidateImportResult>.Failure("forbidden");
        }

        if (request.VacancyId == Guid.Empty)
        {
            return new Result<RecruitingCandidateImportResult>.Failure("invalid_input");
        }

        if (!await database.VacanciesVisibleTo(actor).AnyAsync(row => row.Id == request.VacancyId, cancellationToken))
        {
            return new Result<RecruitingCandidateImportResult>.Failure("not_found");
        }

        var report = new RecruitingCandidateImportRowResult[request.Rows.Length];
        var succeeded = 0;
        for (var index = 0; index < report.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rowNumber = index + 1;
            var row = request.Rows[index];
            var input = new CreateRecruitingCandidateRequest(request.VacancyId, row?.DisplayName ?? "", row?.Email ?? "");
            if (!Validator.TryValidateObject(input, new ValidationContext(input), null, validateAllProperties: true))
            {
                report[index] = new(rowNumber, null, null, "invalid_input");
                continue;
            }

            if (!Guid.TryParseExact(row?.IdempotencyKey, "D", out var key) || key == Guid.Empty)
            {
                report[index] = new(rowNumber, null, null, "invalid_idempotency_key");
                continue;
            }

            Guid? publication = null;
            if (row?.PublicationId is string publicationId)
            {
                if (!Guid.TryParseExact(publicationId, "D", out var parsed) || parsed == Guid.Empty)
                {
                    report[index] = new(rowNumber, null, null, "invalid_publication");
                    continue;
                }

                publication = parsed;
            }

            var imported = await WriteAsync<ImportReceipt>(actor, request.VacancyId,
                vacancy => ImportRowAsync(actor, vacancy, input.DisplayName.Trim(), input.Email.Trim().ToLowerInvariant(),
                    key, publication, cancellationToken), cancellationToken);
            if (imported is Result<ImportReceipt>.Success success)
            {
                report[index] = new(rowNumber, success.Value.CandidateId, success.Value.ApplicationId, null);
                succeeded++;
            }
            else
            {
                report[index] = new(rowNumber, null, null, ((Result<ImportReceipt>.Failure)imported).Code);
            }
        }

        return new Result<RecruitingCandidateImportResult>.Success(new(succeeded, report.Length - succeeded, report));
    }

    private async Task<Result<ImportReceipt>> ImportRowAsync(SessionActor actor, Vacancy vacancy, string name, string email,
        Guid key, Guid? publication, CancellationToken cancellationToken)
    {
        var now = clock.SubmissionTime();
        var candidate = await FindCandidateAsync(vacancy, email, cancellationToken);
        var original = await database.FindSubmissionAsync(vacancy.OrganizationId, actor.UserId, key, now, cancellationToken,
            ApplicationSubmissionRoute.CandidateImport);
        if (original is not null)
        {
            return candidate is not null && candidate.Id == original.CandidateId && vacancy.Id == original.Application.VacancyId
                && publication == original.Application.PublicationId && string.Equals(name, candidate.DisplayName, StringComparison.Ordinal)
                ? new Result<ImportReceipt>.Success(new(original.CandidateId, original.ApplicationId))
                : new Result<ImportReceipt>.Failure("idempotency_conflict");
        }

        if (!IsOpen(vacancy))
        {
            return new Result<ImportReceipt>.Failure("invalid_transition");
        }

        if (!await database.IsValidPublicationAsync(vacancy, publication, cancellationToken))
        {
            return new Result<ImportReceipt>.Failure("invalid_publication");
        }

        if (candidate is not null)
        {
            if (candidate.MergedIntoCandidateId.HasValue)
            {
                return new Result<ImportReceipt>.Failure("candidate_merged");
            }

            if (!string.Equals(name, candidate.DisplayName, StringComparison.Ordinal))
            {
                return new Result<ImportReceipt>.Failure("candidate_exists");
            }

            if (await database.HasActiveApplicationAsync(vacancy.OrganizationId, candidate.Id, vacancy.Id, cancellationToken))
            {
                return new Result<ImportReceipt>.Failure("application_exists");
            }
        }

        candidate ??= AddCandidate(actor, vacancy, name, email, now);
        var created = await database.AddSubmissionAsync(vacancy, candidate.Id, actor.UserId, publication, key, now, cancellationToken,
            ApplicationSubmissionRoute.CandidateImport);
        audit.AddEvent("application_imported_by_hr", true, actor.UserId, actor.SessionId, vacancy.OrganizationId);
        return new Result<ImportReceipt>.Success(new(candidate.Id, created.Id));
    }

    private Task<RecruitingCandidate?> FindCandidateAsync(Vacancy vacancy, string email, CancellationToken cancellationToken) =>
        database.Set<RecruitingCandidate>().AsNoTracking().SingleOrDefaultAsync(row => row.OrganizationId == vacancy.OrganizationId
            && row.IntakeVacancyId == vacancy.Id && row.Email == email, cancellationToken);

    private RecruitingCandidate AddCandidate(SessionActor actor, Vacancy vacancy, string name, string email, DateTimeOffset now)
    {
        var candidate = new RecruitingCandidate(vacancy.OrganizationId, Guid.NewGuid(), null, vacancy.Id, name, email, now);
        database.Add(candidate);
        audit.AddEvent("candidate_created_by_hr", true, actor.UserId, actor.SessionId, vacancy.OrganizationId);
        return candidate;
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

    private static Result<StaffApplicationDetail> Submitted(CandidateApplication row, Guid candidateId, string name) =>
        new Result<StaffApplicationDetail>.Success(new(row.Id, row.VacancyId, row.VacancyTitle, candidateId, name, row.PublicationId,
            row.SubmissionStageId, ApplicationStage.New, null, 1, row.CreatedAt, row.CreatedAt, []));

    private readonly record struct ImportReceipt(Guid CandidateId, Guid ApplicationId);
}
