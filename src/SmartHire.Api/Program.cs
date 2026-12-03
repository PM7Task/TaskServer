using System.Text.Json;
using System.Text.Json.Serialization;
using SmartHire.Api.Errors;
using SmartHire.Api.Health;
using SmartHire.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSmartHirePostgres(builder.Configuration);
builder.Services.AddHealthChecks().AddCheck<PostgresReadinessCheck>("postgres", tags: [HealthEndpoints.ReadinessTag], timeout: TimeSpan.FromSeconds(5));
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

app.MapSmartHireHealth();

app.Run();

static void ConfigureJson(JsonSerializerOptions options)
{
    options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
}

public partial class Program { }
