using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartHire.Application.Communications;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Communications;

internal sealed class StoredMessageEmail(Guid organizationId, Guid messageId, DateTimeOffset nextAttemptAt)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid MessageId { get; private set; } = messageId;
    public DateTimeOffset NextAttemptAt { get; set; } = nextAttemptAt;
    public MessageEmailStatus Status { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}

internal sealed class ApplicationEmailProcessor(SmartHireDbContext database, ApplicationEmailSender sender, AuthPersistence audit,
    TimeProvider clock)
{
    private const int MaxAttempts = 5;

    public async Task<bool> ProcessOneAsync(CancellationToken cancellationToken)
    {
        var now = clock.SubmissionTime();
        var item = await database.Set<StoredMessageEmail>()
            .Where(row => row.Status == MessageEmailStatus.Pending && row.NextAttemptAt <= now)
            .OrderBy(row => row.NextAttemptAt).ThenBy(row => row.MessageId).FirstOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return false;
        }

        try
        {
            if (item.Attempts >= MaxAttempts)
            {
                await FinishAsync(item, MessageEmailStatus.Failed, cancellationToken);
                return true;
            }

            item.Attempts++;
            item.NextAttemptAt = now.AddMinutes(2);
            await database.SaveChangesAsync(cancellationToken);

            var message = await database.Set<StoredApplicationMessage>().AsNoTracking().SingleAsync(row =>
                row.OrganizationId == item.OrganizationId && row.Id == item.MessageId, cancellationToken);
            var address = await database.Users.Where(row => row.IsCandidate && row.EmailConfirmed && row.Id == message.CandidateUserId)
                .Select(row => row.Email).SingleOrDefaultAsync(cancellationToken);
            var stillOwned = await database.ApplicationsForCandidate(message.CandidateUserId)
                .AnyAsync(row => row.OrganizationId == message.OrganizationId && row.Id == message.ApplicationId, cancellationToken);
            if (!stillOwned || !ApplicationEmailSender.TryParse(address, out var recipient))
            {
                await FinishAsync(item, MessageEmailStatus.Failed, cancellationToken);
                return true;
            }

            if (await TrySendAsync(message, recipient, cancellationToken))
            {
                await FinishAsync(item, MessageEmailStatus.Sent, cancellationToken);
            }
            else if (item.Attempts >= MaxAttempts)
            {
                await FinishAsync(item, MessageEmailStatus.Failed, cancellationToken);
            }
            else
            {
                item.NextAttemptAt = clock.SubmissionTime().AddMinutes(item.Attempts);
                await database.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return true;
        }

        return true;
    }

    private async Task FinishAsync(StoredMessageEmail item, MessageEmailStatus status, CancellationToken cancellationToken)
    {
        var sent = status == MessageEmailStatus.Sent;
        item.Status = status;
        item.SentAt = sent ? clock.SubmissionTime() : null;
        await audit.RecordAsync(sent ? "application_email_sent" : "application_email_failed", sent, cancellationToken,
            organizationId: item.OrganizationId);
    }

    private async Task<bool> TrySendAsync(StoredApplicationMessage message, MailAddress recipient, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await sender.SendAsync(message.Id, recipient, message.Subject, message.Body, timeout.Token);
            return true;
        }
        catch (Exception error) when (error is SmtpException or IOException or UnauthorizedAccessException
            || (error is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }
}

internal sealed partial class ApplicationEmailWorker(IServiceScopeFactory scopes, ApplicationEmailSender sender,
    IConfiguration configuration, TimeProvider clock, ILogger<ApplicationEmailWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!sender.IsAvailable || string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres")))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<ApplicationEmailProcessor>().ProcessOneAsync(stoppingToken))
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Application email polling failed ({ErrorType}).")]
    private static partial void PollFailed(ILogger logger, string errorType);
}
