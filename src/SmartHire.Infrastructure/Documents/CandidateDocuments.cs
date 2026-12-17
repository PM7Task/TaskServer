using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Documents;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Onboarding;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Onboardings;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Documents;

internal sealed class CandidateDocuments(SmartHireDbContext database, IDocumentQuarantine quarantine, TimeProvider clock) : IDocuments
{
    public async Task<Result<DocumentMetadata>> UploadAsync(SessionActor actor, Guid ownerId, DocumentPurpose purpose,
        string fileName, Stream content, long size, CancellationToken cancellationToken, Guid? onboardingId = null)
    {
        if (!IsCandidate(actor) || ownerId != actor.UserId)
        {
            return new Result<DocumentMetadata>.Failure("forbidden");
        }

        if (purpose is not (DocumentPurpose.Resume or DocumentPurpose.Onboarding)
            || (purpose == DocumentPurpose.Onboarding) != onboardingId.HasValue || onboardingId == Guid.Empty
            || size <= 0 || !DocumentContent.IsFileNameValid(fileName))
        {
            return new Result<DocumentMetadata>.Failure("invalid_input");
        }

        if (size > IDocuments.MaxFileSize)
        {
            return new Result<DocumentMetadata>.Failure("file_too_large");
        }

        Guid? organizationId = null;
        if (onboardingId is Guid id)
        {
            organizationId = await OpenOnboardings(actor.UserId, id).Select(row => (Guid?)row.OrganizationId).SingleOrDefaultAsync(cancellationToken);
            if (organizationId is null)
            {
                return new Result<DocumentMetadata>.Failure("not_found");
            }
        }

        var bytes = new byte[checked((int)size)];
        if (await content.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken) != size)
        {
            return new Result<DocumentMetadata>.Failure("invalid_input");
        }

        var extra = new byte[1];
        if (await content.ReadAsync(extra, cancellationToken) != 0)
        {
            return new Result<DocumentMetadata>.Failure(size == IDocuments.MaxFileSize ? "file_too_large" : "invalid_input");
        }

        using var validated = new MemoryStream(bytes, writable: false);
        var mediaType = DocumentContent.Detect(fileName, bytes, validated);
        if (mediaType is null)
        {
            return new Result<DocumentMetadata>.Failure("invalid_media");
        }

        var document = new StoredDocument
        {
            Id = Guid.NewGuid(),
            StorageKey = Guid.NewGuid(),
            OwnerId = ownerId,
            Purpose = purpose,
            OrganizationId = organizationId,
            OnboardingId = onboardingId,
            FileName = fileName,
            MediaType = mediaType,
            Size = size,
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            ScanStatus = DocumentScanStatus.Pending,
            CreatedAt = clock.SubmissionTime()
        };

        // A failed or interrupted upload can leave a private object without committed metadata.
        var cleanup = new StoredDocumentDeletion
        {
            DocumentId = document.Id,
            StorageKey = document.StorageKey,
            NextAttemptAt = document.CreatedAt.AddHours(1)
        };
        database.Set<StoredDocumentDeletion>().Add(cleanup);
        await database.SaveChangesAsync(cancellationToken);

        validated.Position = 0;
        if (!await quarantine.StoreAsync(document.StorageKey, validated, cancellationToken))
        {
            return new Result<DocumentMetadata>.Failure("service_unavailable");
        }

        if (organizationId is Guid organization)
        {
            await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
            if (await database.LockOrganizationAsync(organization, cancellationToken) is null
                || !await OpenOnboardings(actor.UserId, onboardingId!.Value).AnyAsync(row => row.OrganizationId == organization, cancellationToken))
            {
                return new Result<DocumentMetadata>.Failure("not_found");
            }

            await SaveDocumentAsync(document, cleanup, actor, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            await SaveDocumentAsync(document, cleanup, actor, cancellationToken);
        }

        return new Result<DocumentMetadata>.Success(ToMetadata(document));
    }

    private async Task SaveDocumentAsync(StoredDocument document, StoredDocumentDeletion cleanup, SessionActor actor, CancellationToken cancellationToken)
    {
        database.Remove(cleanup);
        database.Set<StoredDocument>().Add(document);
        database.AddDocumentEvent(document, "document_quarantined", clock.SubmissionTime(), actor.UserId, actor.SessionId);
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<Result<DocumentMetadata>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        var document = await VisibleTo(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        return document is null
            ? new Result<DocumentMetadata>.Failure("not_found")
            : new Result<DocumentMetadata>.Success(ToMetadata(document));
    }

    public async Task<Result<DocumentDownload>> DownloadAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        var visible = VisibleTo(actor);
        var document = await visible.SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (document is null)
        {
            return new Result<DocumentDownload>.Failure("not_found");
        }

        if (document.ScanStatus != DocumentScanStatus.Clean)
        {
            return new Result<DocumentDownload>.Failure("document_not_clean");
        }

        var bytes = await document.ReadVerifiedAsync(quarantine, cancellationToken);
        if (bytes is null)
        {
            return new Result<DocumentDownload>.Failure("service_unavailable");
        }

        if (!await visible.AnyAsync(row => row.Id == id, cancellationToken)
            || (actor.Role == UserRole.Hr && !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken)))
        {
            return new Result<DocumentDownload>.Failure("not_found");
        }

        database.AddDocumentEvent(document, "document_downloaded", clock.SubmissionTime(), actor.UserId, actor.SessionId);
        await database.SaveChangesAsync(cancellationToken);
        return new Result<DocumentDownload>.Success(new(document.FileName, document.MediaType, bytes));
    }

    public async Task<Result<bool>> DeleteAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return new Result<bool>.Failure("not_found");
        }

        while (true)
        {
            var document = await database.Set<StoredDocument>().SingleOrDefaultAsync(row =>
                row.Id == id && row.OwnerId == actor.UserId, cancellationToken);
            if (document is null)
            {
                return new Result<bool>.Failure("not_found");
            }

            database.ScheduleDeletion(document, "document_deletion_requested", clock.SubmissionTime(), actor.UserId, actor.SessionId);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
                return new Result<bool>.Success(true);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The worker can update a scan result while a candidate is deleting the document.
                database.ChangeTracker.Clear();
            }
        }
    }

    public async Task<Result<PagedResult<DocumentMetadata>>> ListAsync(SessionActor actor, PageRequest page,
        CancellationToken cancellationToken, Guid? onboardingId = null)
    {
        var candidate = IsCandidate(actor);
        if (!candidate && (!onboardingId.HasValue || actor.Role != UserRole.Hr || !actor.CanReadVacancies()))
        {
            return new Result<PagedResult<DocumentMetadata>>.Failure("forbidden");
        }

        var visible = VisibleTo(actor);
        if (onboardingId is Guid id)
        {
            var onboardings = candidate ? database.OnboardingsForCandidate(actor.UserId) : StaffOnboardings(actor);
            if (!await onboardings.AnyAsync(row => row.Id == id, cancellationToken))
            {
                return new Result<PagedResult<DocumentMetadata>>.Failure("not_found");
            }

            visible = visible.Where(row => row.OnboardingId == id);
        }

        var ordered = visible.OrderByDescending(row => row.CreatedAt).ThenBy(row => row.Id);
        var rows = await DatabasePaging.ReadAsync(ordered, page, cancellationToken);
        return new Result<PagedResult<DocumentMetadata>>.Success(new(rows.Items.Select(ToMetadata).ToArray(),
            page.Page, page.PageSize, rows.Total));
    }

    private IQueryable<StoredDocument> VisibleTo(SessionActor actor)
    {
        var documents = database.Set<StoredDocument>().AsNoTracking();
        if (IsCandidate(actor))
        {
            return documents.Where(row => row.OwnerId == actor.UserId);
        }

        if (actor.Role != UserRole.Hr || !actor.CanReadVacancies())
        {
            return documents.Where(_ => false);
        }

        var onboardings = StaffOnboardings(actor);
        return documents.Where(row => row.Purpose == DocumentPurpose.Onboarding && onboardings.Any(onboarding =>
            onboarding.OrganizationId == row.OrganizationId && onboarding.Id == row.OnboardingId));
    }

    private IQueryable<Onboarding> StaffOnboardings(SessionActor actor) => database.OnboardingsForStaff(actor)
        .Where(row => row.Status != OnboardingStatus.NoShow && row.Status != OnboardingStatus.Cancelled);

    private IQueryable<Onboarding> OpenOnboardings(Guid userId, Guid id) => database.OnboardingsForCandidate(userId)
        .Where(row => row.Id == id && (row.Status == OnboardingStatus.Planned || row.Status == OnboardingStatus.InProgress
            || row.Status == OnboardingStatus.Ready));

    private static bool IsCandidate(SessionActor actor) => actor is { Role: UserRole.Candidate, OrganizationId: null, MembershipId: null };

    private static DocumentMetadata ToMetadata(StoredDocument row) =>
        new(row.Id, row.FileName, row.MediaType, row.Size, row.ScanStatus, row.CreatedAt, row.Purpose) { OnboardingId = row.OnboardingId };
}

internal sealed class StoredDocument
{
    public Guid Id { get; init; }
    public Guid OwnerId { get; init; }
    public Guid? OrganizationId { get; init; }
    public Guid? OnboardingId { get; init; }
    public Guid StorageKey { get; init; }
    public required string FileName { get; init; }
    public required string MediaType { get; init; }
    public required string Sha256 { get; init; }
    public long Size { get; init; }
    public DocumentPurpose Purpose { get; init; }
    public DocumentScanStatus ScanStatus { get; set; }
    public DateTimeOffset? ScanAttemptedAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; }

    public async Task<byte[]?> ReadVerifiedAsync(IDocumentQuarantine quarantine, CancellationToken cancellationToken)
    {
        var bytes = await quarantine.ReadAsync(StorageKey, checked((int)Size), cancellationToken);
        return bytes is not null && bytes.LongLength == Size
            && Convert.ToHexString(SHA256.HashData(bytes)).Equals(Sha256, StringComparison.Ordinal) ? bytes : null;
    }
}
