using System.Net.Http;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SmartHire.Application.Documents;

namespace SmartHire.Infrastructure.Documents;

public static class DocumentStorageConfiguration
{
    public static IServiceCollection AddSmartHireDocuments(this IServiceCollection services)
    {
        services.AddScoped<IDocuments, CandidateDocuments>();
        services.AddSingleton<IDocumentQuarantine, S3DocumentQuarantine>();
        services.AddSingleton<IDocumentScanner, ClamDocumentScanner>();
        services.AddScoped<DocumentScanProcessor>();
        services.AddScoped<DocumentDeletionProcessor>();
        services.AddHostedService<DocumentScanWorker>();
        return services;
    }
}

internal sealed partial class S3DocumentQuarantine : IDocumentQuarantine, IDisposable
{
    private readonly AmazonS3Client? client;
    private readonly string? bucket;
    private readonly ILogger<S3DocumentQuarantine> logger;

    public S3DocumentQuarantine(IConfiguration configuration, ILogger<S3DocumentQuarantine> logger)
    {
        this.logger = logger;
        var section = configuration.GetSection("Documents:Storage");
        bucket = section["Bucket"];
        var accessKey = section["AccessKey"];
        var secretKey = section["SecretKey"];
        if (Uri.TryCreate(section["Endpoint"], UriKind.Absolute, out var endpoint)
            && (endpoint.Scheme is "https" or "http") && !string.IsNullOrWhiteSpace(bucket)
            && !string.IsNullOrWhiteSpace(accessKey) && !string.IsNullOrWhiteSpace(secretKey))
        {
            client = new AmazonS3Client(accessKey, secretKey, new AmazonS3Config
            {
                ServiceURL = endpoint.AbsoluteUri,
                ForcePathStyle = true,
                AuthenticationRegion = section["Region"] ?? "us-east-1",
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                UseHttp = endpoint.Scheme == "http"
            });
        }
    }

    public async Task<bool> StoreAsync(Guid key, Stream content, CancellationToken cancellationToken)
    {
        if (client is null)
        {
            StorageUnavailable(logger);
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await client.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = $"quarantine/{key:N}",
                ContentType = "application/octet-stream",
                InputStream = content,
                AutoCloseStream = false,
                UseChunkEncoding = false
            }, timeout.Token);
            return true;
        }
        catch (Exception error) when (error is AmazonServiceException or HttpRequestException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            StorageUnavailable(logger);
            return false;
        }
    }

    public void Dispose() => client?.Dispose();

    public async Task<byte[]?> ReadAsync(Guid key, int size, CancellationToken cancellationToken)
    {
        if (client is null)
        {
            StorageUnavailable(logger);
            return null;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var response = await client.GetObjectAsync(bucket, $"quarantine/{key:N}", timeout.Token);
            if (response.ContentLength != size)
            {
                return null;
            }

            var bytes = new byte[size];
            var stream = response.ResponseStream;
            if (await stream.ReadAtLeastAsync(bytes, size, throwOnEndOfStream: false, timeout.Token) != size
                || await stream.ReadAsync(new byte[1], timeout.Token) != 0)
            {
                return null;
            }

            return bytes;
        }
        catch (Exception error) when (error is AmazonServiceException or HttpRequestException or IOException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            StorageUnavailable(logger);
            return null;
        }
    }

    public async Task<bool> DeleteAsync(Guid key, CancellationToken cancellationToken)
    {
        if (client is null)
        {
            StorageUnavailable(logger);
            return false;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await client.DeleteObjectAsync(bucket, $"quarantine/{key:N}", timeout.Token);
            return true;
        }
        catch (Exception error) when (error is AmazonServiceException or HttpRequestException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            StorageUnavailable(logger);
            return false;
        }
    }

    [LoggerMessage(EventId = 1, Level = LogLevel.Warning, Message = "Document quarantine storage unavailable")]
    private static partial void StorageUnavailable(ILogger logger);
}
