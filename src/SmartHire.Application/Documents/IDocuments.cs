using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Documents;

public enum DocumentPurpose { Resume, Onboarding }

public enum DocumentScanStatus { Pending, Clean, Infected }

public sealed record DocumentMetadata(Guid Id, string FileName, string MediaType, long Size,
    DocumentScanStatus ScanStatus, DateTimeOffset CreatedAt, DocumentPurpose Purpose)
{
    public Guid? OnboardingId { get; init; }
}

public sealed record DocumentDownload(string FileName, string MediaType, byte[] Content);

public interface IDocuments
{
    const int MaxFileSize = 10 * 1024 * 1024;

    Task<Result<DocumentMetadata>> UploadAsync(SessionActor actor, Guid ownerId, DocumentPurpose purpose,
        string fileName, Stream content, long size, CancellationToken cancellationToken, Guid? onboardingId = null);
    Task<Result<DocumentMetadata>> GetAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<DocumentDownload>> DownloadAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<bool>> DeleteAsync(SessionActor actor, Guid id, CancellationToken cancellationToken);
    Task<Result<PagedResult<DocumentMetadata>>> ListAsync(SessionActor actor, PageRequest page,
        CancellationToken cancellationToken, Guid? onboardingId = null);
}

public interface IDocumentQuarantine
{
    Task<bool> StoreAsync(Guid key, Stream content, CancellationToken cancellationToken);
    Task<byte[]?> ReadAsync(Guid key, int size, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid key, CancellationToken cancellationToken);
}

public interface IDocumentScanner
{
    Task<DocumentScanStatus> ScanAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
}
