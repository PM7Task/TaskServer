using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartHire.Application.Documents;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Documents;

internal sealed class DocumentScanProcessor(SmartHireDbContext database, IDocumentQuarantine quarantine,
    IDocumentScanner scanner, TimeProvider clock)
{
    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        var now = clock.SubmissionTime();
        var retryBefore = now.AddMinutes(-1);
        var row = await database.Set<StoredDocument>()
            .Where(item => item.ScanStatus == DocumentScanStatus.Pending
                && (item.ScanAttemptedAt == null || item.ScanAttemptedAt <= retryBefore))
            .OrderBy(item => item.CreatedAt).ThenBy(item => item.Id).FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return false;
        }

        try
        {
            row.ScanAttemptedAt = now < row.CreatedAt ? row.CreatedAt : now;
            await database.SaveChangesAsync(cancellationToken);
            var bytes = await row.ReadVerifiedAsync(quarantine, cancellationToken);
            var result = bytes is null ? DocumentScanStatus.Pending : await scanner.ScanAsync(bytes, cancellationToken);
            if (result is DocumentScanStatus.Clean or DocumentScanStatus.Infected)
            {
                row.ScanStatus = result;
                database.AddDocumentEvent(row, result == DocumentScanStatus.Clean ? "document_scan_clean" : "document_scan_infected",
                    clock.SubmissionTime());
                await database.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return true;
        }

        return true;
    }
}

internal sealed partial class DocumentScanWorker(IServiceScopeFactory scopes, TimeProvider clock,
    IConfiguration configuration, ILogger<DocumentScanWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var scannerEnabled = !string.IsNullOrWhiteSpace(configuration["Documents:Scanner:Host"]);
        var storageConfigured = !string.IsNullOrWhiteSpace(configuration["Documents:Storage:Endpoint"]);
        if ((!scannerEnabled && !storageConfigured) || string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres")))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<DocumentDeletionProcessor>().ProcessOneAsync(stoppingToken)
                    || (scannerEnabled && await scope.ServiceProvider.GetRequiredService<DocumentScanProcessor>().ProcessOneAsync(stoppingToken)))
                {
                    continue;
                }
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                PollFailed(logger, error.GetType().Name);
            }

            await Task.Delay(TimeSpan.FromSeconds(2), clock, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Document scan polling failed ({ErrorType})")]
    private static partial void PollFailed(ILogger logger, string errorType);
}
