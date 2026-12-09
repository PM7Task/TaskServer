using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SmartHire.Application.Documents;

namespace SmartHire.Infrastructure.Documents;

internal sealed partial class ClamDocumentScanner(IConfiguration configuration, ILogger<ClamDocumentScanner> logger)
    : IDocumentScanner
{
    public async Task<DocumentScanStatus> ScanAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        var host = configuration["Documents:Scanner:Host"];
        var port = configuration.GetValue("Documents:Scanner:Port", 3310);
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
        {
            return DocumentScanStatus.Pending;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var connection = new TcpClient();
            await connection.ConnectAsync(host, port, timeout.Token);
            await using var stream = connection.GetStream();
            return await ScanStreamAsync(stream, content, timeout.Token);
        }
        catch (Exception error) when (error is SocketException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            ScannerUnavailable(logger);
            return DocumentScanStatus.Pending;
        }
    }

    private static async Task<DocumentScanStatus> ScanStreamAsync(Stream stream, ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken)
    {
        await stream.WriteAsync("zINSTREAM\0"u8.ToArray(), cancellationToken);
        var header = new byte[sizeof(int)];
        const int chunkSize = 64 * 1024;
        for (var offset = 0; offset < content.Length; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, content.Length - offset);
            BinaryPrimitives.WriteInt32BigEndian(header, count);
            await stream.WriteAsync(header, cancellationToken);
            await stream.WriteAsync(content.Slice(offset, count), cancellationToken);
        }

        Array.Clear(header);
        await stream.WriteAsync(header, cancellationToken);
        var reply = new byte[1024];
        var length = 0;
        while (length < reply.Length)
        {
            var count = await stream.ReadAsync(reply.AsMemory(length), cancellationToken);
            if (count == 0)
            {
                break;
            }

            var terminator = Array.IndexOf(reply, (byte)0, length, count);
            if (terminator >= 0)
            {
                var message = Encoding.ASCII.GetString(reply, 0, terminator);
                return message == "stream: OK" ? DocumentScanStatus.Clean
                    : message.StartsWith("stream: ", StringComparison.Ordinal) && message.EndsWith(" FOUND", StringComparison.Ordinal)
                        ? DocumentScanStatus.Infected : DocumentScanStatus.Pending;
            }

            length += count;
        }

        return DocumentScanStatus.Pending;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document scanner unavailable")]
    private static partial void ScannerUnavailable(ILogger logger);
}
