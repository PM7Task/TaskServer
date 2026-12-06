using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed class ApplicationTransfers(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IApplicationTransfers
{
    public async Task<Result<ApplicationTransferReceipt>> TransferAsync(SessionActor actor, Guid id, TransferApplicationRequest request,
        CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return Failure("forbidden");
        }

        if (id == Guid.Empty || request.TargetVacancyId == Guid.Empty)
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
        var source = await database.ApplicationsForVacancies(vacancies).AsTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        var vacancy = await vacancies.AsNoTracking().SingleOrDefaultAsync(row => row.Id == request.TargetVacancyId, cancellationToken);
        if (source is null || vacancy is null)
        {
            return Failure("not_found");
        }

        if (source.VacancyId == vacancy.Id)
        {
            return Failure("invalid_input");
        }

        if (source.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        if (!source.CanWithdraw)
        {
            return Failure("invalid_transition");
        }

        if (vacancy.Status != VacancyStatus.Published || !vacancy.ApprovedAt.HasValue || !vacancy.PublishedAt.HasValue)
        {
            return Failure("vacancy_not_open");
        }

        if (await database.HasActiveApplicationAsync(organization, source.CandidateId, vacancy.Id, cancellationToken))
        {
            return Failure("application_exists");
        }

        var entry = await database.FindPipelineEntryAsync(vacancy, cancellationToken);
        var target = source.TransferTo(vacancy.Id, vacancy.Title, clock.SubmissionTime(), entry);
        database.Add(target);
        database.AddApplicationEvent(source, ApplicationOutboxEvent.Transferred);
        database.AddApplicationEvent(target, ApplicationOutboxEvent.ReceivedByTransfer);
        var transfer = new StoredApplicationTransfer(Guid.NewGuid(), organization, source.Id, target.Id, actor.MembershipId!.Value,
            request.Reason.Trim(), source.UpdatedAt);
        database.Add(transfer);
        try
        {
            await audit.RecordAsync("application_transferred", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure("version_conflict");
        }

        return new Result<ApplicationTransferReceipt>.Success(new(transfer.Id, source.Id, source.Version, target.Id, vacancy.Id,
            target.Version, transfer.OccurredAt));
    }

    private static Result<ApplicationTransferReceipt> Failure(string code) => new Result<ApplicationTransferReceipt>.Failure(code);
}
