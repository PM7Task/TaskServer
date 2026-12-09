using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SmartHire.Infrastructure.Interviews;
using SmartHire.Infrastructure.Offers;

namespace SmartHire.Infrastructure.Applications;

public static class ApplicationOutboxServices
{
    public static IServiceCollection AddApplicationOutbox(this IServiceCollection services)
    {
        services.AddScoped<ApplicationOutboxProcessor>();
        services.AddScoped<InterviewReminderProcessor>();
        services.AddScoped<OfferResponseNotifier>();
        return services.AddHostedService<ApplicationOutboxWorker>();
    }
}

internal sealed partial class ApplicationOutboxWorker(IServiceScopeFactory scopes, TimeProvider clock, IConfiguration configuration,
    ILogger<ApplicationOutboxWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Outbox:Enabled", true) || string.IsNullOrWhiteSpace(configuration.GetConnectionString("Postgres")))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var applicationMessage = await scope.ServiceProvider.GetRequiredService<ApplicationOutboxProcessor>().ProcessOneAsync(stoppingToken);
                var interviewReminder = await scope.ServiceProvider.GetRequiredService<InterviewReminderProcessor>().ProcessOneAsync(stoppingToken);
                var offerResponse = await scope.ServiceProvider.GetRequiredService<OfferResponseNotifier>().ProcessOneAsync(stoppingToken);
                if (applicationMessage || interviewReminder || offerResponse)
                {
                    continue;
                }
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                LogPollingFailure(logger, error.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(10), clock, stoppingToken);
                continue;
            }

            await Task.Delay(TimeSpan.FromSeconds(1), clock, stoppingToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notification processing failed ({ErrorType}).")]
    private static partial void LogPollingFailure(ILogger logger, string errorType);
}
