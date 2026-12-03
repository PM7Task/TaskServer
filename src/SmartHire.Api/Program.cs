using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("../openapi/v1.json", "SmartHire v1"));
}

app.MapGet("/health/live", async (HttpContext context, HealthCheckService healthChecks, CancellationToken cancellationToken) =>
    {
        // Liveness must remain independent of external services.
        var report = await healthChecks.CheckHealthAsync(_ => false, cancellationToken);
        context.Response.Headers.CacheControl = "no-store";
        return Results.Text(report.Status.ToString(), "text/plain");
    })
    .WithSummary("Check that the API process is responding")
    .Produces<string>(StatusCodes.Status200OK, "text/plain");

app.Run();

public partial class Program { }
