using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Identity;
using SmartHire.Api.Applications;
using SmartHire.Api.Assessments;
using SmartHire.Api.Documents;
using SmartHire.Api.Errors;
using SmartHire.Api.Health;
using SmartHire.Api.Identity;
using SmartHire.Api.Interviews;
using SmartHire.Api.Offers;
using SmartHire.Application.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Documents;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

var seedDemo = args is ["--seed-demo"];
var builder = WebApplication.CreateBuilder(seedDemo ? [] : args);
builder.Services.AddSmartHirePostgres(builder.Configuration);
builder.Services.AddSmartHireIdentity();
builder.Services.AddSmartHireDocuments();
builder.Services.AddSingleton(provider => new ConsentPolicy(provider.GetRequiredService<IConfiguration>()
    .GetSection("ConsentPolicies").Get<Dictionary<string, string>>() ?? []));
new IdentityBuilder(typeof(SmartHireUser), builder.Services).AddDefaultTokenProviders();
builder.Services.AddDataProtection();
builder.Services.AddSingleton<IAccountDelivery, LocalAccountDelivery>();
builder.AddSmartHireAuth();
builder.Services.AddHealthChecks().AddCheck<PostgresReadinessCheck>("postgres", tags: [HealthEndpoints.ReadinessTag], timeout: TimeSpan.FromSeconds(5));
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = ApiProblemDetails.Customize);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddApplicationOutbox();
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.AllowInputFormatterExceptionMessages = false;
    ConfigureJson(options.JsonSerializerOptions);
});
builder.Services.ConfigureHttpJsonOptions(options => ConfigureJson(options.SerializerOptions));
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<AuthOpenApiTransformer>()
    .AddOperationTransformer(AuthOpenApiTransformer.ApplyRequirement)
    .AddOperationTransformer(ApplicationOpenApi.DescribeDetailAsync)
    .AddOperationTransformer(InterviewOpenApi.DescribeDetailAsync)
    .AddOperationTransformer(AssessmentOpenApi.DescribeDetailAsync)
    .AddOperationTransformer(OfferOpenApi.DescribeDetailAsync)
    .AddOperationTransformer(DocumentOpenApi.DescribeUploadAsync)
    .AddSchemaTransformer(AuthOpenApiTransformer.DescribeProblemDetails));

await using var app = builder.Build();
if (seedDemo)
{
    DemoDataSeeder.EnsureAllowed(app.Environment);
    await using var scope = app.Services.CreateAsyncScope();
    var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
    await seeder.SeedAsync(app.Configuration["DemoSeed:Password"], app.Lifetime.ApplicationStopping);
    return;
}
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options => options.SwaggerEndpoint("../openapi/v1.json", "SmartHire v1"));
}

app.MapSmartHireHealth();

await app.RunAsync();

static void ConfigureJson(JsonSerializerOptions options)
{
    options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
}

public partial class Program { }
