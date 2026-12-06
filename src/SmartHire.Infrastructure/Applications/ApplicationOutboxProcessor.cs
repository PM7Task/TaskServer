using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Applications;

internal sealed partial class ApplicationOutboxProcessor(SmartHireDbContext database, TimeProvider clock, ILogger<ApplicationOutboxProcessor> logger)
{
    internal async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var now = clock.SubmissionTime();
        var claimed = await database.Set<ApplicationOutboxMessage>().FromSql($"""
            SELECT * FROM outbox_messages
            WHERE processed_at IS NULL AND dead_lettered_at IS NULL AND available_at <= {now}
            ORDER BY available_at, id
            LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(cancellationToken);
        var message = claimed.SingleOrDefault();
        if (message is null)
        {
            return false;
        }

        const string savepoint = "outbox_delivery";
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        try
        {
            await MaterializeAsync(message, cancellationToken);
            message.ProcessedAt = clock.SubmissionTime();
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
            database.ChangeTracker.Clear();
            database.Attach(message);
            message.ProcessedAt = null;
            message.Attempts++;
            var failedAt = clock.SubmissionTime();
            if (message.Attempts >= 5)
            {
                message.DeadLetteredAt = failedAt;
            }
            else
            {
                message.AvailableAt = failedAt.AddSeconds(1 << message.Attempts).AddMilliseconds(Random.Shared.Next(1000));
            }

            await database.SaveChangesAsync(cancellationToken);
            LogDeliveryFailure(logger, message.Id, message.Attempts, message.DeadLetteredAt.HasValue, error.GetType().Name);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private async Task MaterializeAsync(ApplicationOutboxMessage message, CancellationToken cancellationToken)
    {
        if (message.Event is ApplicationOutboxEvent.Submitted or ApplicationOutboxEvent.ReceivedByTransfer)
        {
            var destination = await (from application in database.Set<CandidateApplication>().AsNoTracking()
                                     join vacancy in database.Set<Vacancy>().AsNoTracking()
                                         on new { application.OrganizationId, application.VacancyId }
                                         equals new { vacancy.OrganizationId, VacancyId = vacancy.Id }
                                     join member in database.Memberships.AsNoTracking()
                                         on new { vacancy.OrganizationId, Id = vacancy.RecruiterMembershipId }
                                         equals new { member.OrganizationId, Id = (Guid?)member.Id }
                                     where application.Id == message.ApplicationId && application.OrganizationId == message.OrganizationId
                                     select new { member.UserId, member.Id, vacancy.DepartmentId }).SingleOrDefaultAsync(cancellationToken);
            if (destination is not null && await database.AssignmentAppliesAsync(message.OrganizationId, destination.DepartmentId,
                destination.Id, UserRole.Hr, cancellationToken))
            {
                database.Add(new StoredApplicationNotification(message.Id, message.OrganizationId, message.ApplicationId, destination.UserId,
                    destination.Id, ApplicationNotificationType.NewApplication, message.Stage, message.OccurredAt));
            }

            return;
        }

        var user = await (from application in database.Set<CandidateApplication>().AsNoTracking()
                          join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                              on new { application.OrganizationId, Id = application.CandidateId } equals new { candidate.OrganizationId, candidate.Id }
                          where application.Id == message.ApplicationId && application.OrganizationId == message.OrganizationId
                              && application.CandidateId == message.CandidateId
                          select candidate.UserId).SingleOrDefaultAsync(cancellationToken);
        if (user is Guid userId)
        {
            database.Add(new StoredApplicationNotification(message.Id, message.OrganizationId, message.ApplicationId, userId, null,
                ApplicationNotificationType.ApplicationStatusChanged, message.Stage, message.OccurredAt));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application outbox message {MessageId} failed on attempt {Attempt} ({ErrorType}). Dead letter: {DeadLettered}.")]
    private static partial void LogDeliveryFailure(ILogger logger, Guid messageId, int attempt, bool deadLettered, string errorType);
}
