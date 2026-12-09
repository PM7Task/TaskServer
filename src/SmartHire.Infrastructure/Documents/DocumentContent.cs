using System.IO.Compression;

namespace SmartHire.Infrastructure.Documents;

internal static class DocumentContent
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] ZipSignature = [0x50, 0x4B, 0x03, 0x04];

    public static bool IsFileNameValid(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName) && fileName.Length <= 255
        && !fileName.Contains('/') && !fileName.Contains('\\') && !fileName.Contains(':')
        && !fileName.Any(char.IsControl);

    public static string? Detect(string fileName, ReadOnlySpan<byte> bytes, Stream content) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".pdf" when bytes.StartsWith("%PDF-"u8) => "application/pdf",
            ".png" when bytes.StartsWith(PngSignature) => "image/png",
            ".jpg" or ".jpeg" when bytes.StartsWith(JpegSignature) => "image/jpeg",
            ".docx" when bytes.StartsWith(ZipSignature) && IsDocx(content) =>
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            _ => null
        };

    private static bool IsDocx(Stream content)
    {
        try
        {
            using var archive = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            return archive.GetEntry("[Content_Types].xml") is not null
                && archive.GetEntry("word/document.xml") is not null;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }
}
