using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using SmartHire.Api.Errors;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHealthChecks();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblemDetails.Customize);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.AllowInputFormatterExceptionMessages = false;
    ConfigureJson(options.JsonSerializerOptions);
});
builder.Services.ConfigureHttpJsonOptions(options => ConfigureJson(options.SerializerOptions));
builder.Services.AddOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapControllers();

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

static void ConfigureJson(JsonSerializerOptions options)
{
    options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
}

public partial class Program { }
