using System.Diagnostics;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Documents;

internal static class DocumentAudit
{
    public static void AddDocumentEvent(this SmartHireDbContext database, StoredDocument document, string code,
        DateTimeOffset occurredAt, Guid? actorId = null, Guid? sessionId = null) =>
        database.Set<StoredDocumentEvent>().Add(new StoredDocumentEvent
        {
            Id = Guid.NewGuid(),
            DocumentId = document.Id,
            ActorId = actorId,
            SessionId = sessionId,
            Code = code,
            TraceId = Activity.Current?.TraceId.ToString(),
            OccurredAt = occurredAt
        });

    public static void AddDeletionCompletedEvent(this SmartHireDbContext database, Guid documentId, DateTimeOffset occurredAt) =>
        database.Set<StoredDocumentEvent>().Add(new StoredDocumentEvent
        {
            Id = Guid.NewGuid(),
            DocumentId = documentId,
            Code = "document_object_deleted",
            TraceId = Activity.Current?.TraceId.ToString(),
            OccurredAt = occurredAt
        });
}

internal sealed class StoredDocumentEvent
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid? ActorId { get; init; }
    public Guid? SessionId { get; init; }
    public required string Code { get; init; }
    public string? TraceId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
}
