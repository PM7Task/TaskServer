using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace SmartHire.Api.Health;

internal static class HealthEndpoints
{
    public const string ReadinessTag = "ready";

    public static void MapSmartHireHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/health/live", CheckLiveness)
            .WithSummary("Check that the API process is responding")
            .Produces<string>(StatusCodes.Status200OK, "text/plain");

        endpoints.MapGet("/health/ready", CheckReadiness)
            .WithSummary("Check that PostgreSQL is reachable and migrated")
            .Produces<string>(StatusCodes.Status200OK, "text/plain")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> CheckLiveness(HttpContext context, HealthCheckService health, CancellationToken cancellationToken)
    {
        var report = await health.CheckHealthAsync(_ => false, cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(report.Status.ToString(), "text/plain");
    }

    private static async Task<IResult> CheckReadiness(HttpContext context, HealthCheckService health, CancellationToken cancellationToken)
    {
        var report = await health.CheckHealthAsync(check => check.Tags.Contains(ReadinessTag), cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return report.Status == HealthStatus.Healthy
            ? Results.Text(report.Status.ToString(), "text/plain")
            : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, detail: "A required service is unavailable.");
    }
}
