using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SmartHire.Application.Documents;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Documents;

internal static class DocumentDeletion
{
    public static void ScheduleDeletion(this SmartHireDbContext database, StoredDocument document, string code,
        DateTimeOffset occurredAt, Guid? actorId = null, Guid? sessionId = null)
    {
        database.Set<StoredDocumentDeletion>().Add(new StoredDocumentDeletion
        {
            DocumentId = document.Id,
            StorageKey = document.StorageKey,
            NextAttemptAt = occurredAt
        });
        database.Remove(document);
        database.AddDocumentEvent(document, code, occurredAt, actorId, sessionId);
    }
}

internal sealed class StoredDocumentDeletion
{
    public Guid DocumentId { get; init; }
    public Guid StorageKey { get; init; }
    public DateTimeOffset NextAttemptAt { get; set; }
}

internal sealed class DocumentDeletionProcessor(SmartHireDbContext database, IDocumentQuarantine quarantine,
    TimeProvider clock, IConfiguration configuration)
{
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        var now = clock.SubmissionTime();
        var pending = await database.Set<StoredDocumentDeletion>().Where(item => item.NextAttemptAt <= now)
            .OrderBy(item => item.NextAttemptAt).ThenBy(item => item.DocumentId).FirstOrDefaultAsync(cancellationToken);
        try
        {
            if (pending is not null)
            {
                pending.NextAttemptAt = now.AddMinutes(1);
                await database.SaveChangesAsync(cancellationToken);
                if (await quarantine.DeleteAsync(pending.StorageKey, cancellationToken))
                {
                    database.Remove(pending);
                    database.AddDeletionCompletedEvent(pending.DocumentId, clock.SubmissionTime());
                    await database.SaveChangesAsync(cancellationToken);
                }

                return true;
            }

            return await ScheduleExpiredAsync(now, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return true;
        }
    }

    private async Task<bool> ScheduleExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!int.TryParse(configuration["Documents:ResumeRetentionDays"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var days)
            || days < 1 || days > (now - DateTimeOffset.MinValue).TotalDays)
        {
            return false;
        }

        var expiration = now.AddDays(-days);
        var expired = await database.Set<StoredDocument>().Where(item =>
                item.Purpose == DocumentPurpose.Resume && item.CreatedAt <= expiration)
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).FirstOrDefaultAsync(cancellationToken);
        if (expired is null)
        {
            return false;
        }

        database.ScheduleDeletion(expired, "document_retention_expired", now);
        await database.SaveChangesAsync(cancellationToken);
        return true;
    }
}
