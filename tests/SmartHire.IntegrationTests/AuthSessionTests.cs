using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class AuthSessionTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static bool DatabaseAvailable => PostgresTestDatabase.IsAvailable;

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable local PostgreSQL instance.")]
    public async Task RefreshReplayRevokesTheSessionAndPasswordsAreChecked()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres);
        await MigrateAsync(factory, cancellation);

        using var client = factory.CreateClient();
        var password = CreatePassword();
        var request = new RegisterRequest("new-candidate@example.invalid", password, "New Candidate");
        using var invalid = await client.PostAsJsonAsync("/api/v1/auth/register",
            new { request.Email, request.Password, request.DisplayName, role = "admin" }, cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        using var registered = await client.PostAsJsonAsync("/api/v1/auth/register", request, cancellation);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var auth = Assert.IsType<AuthResponse>(await registered.Content.ReadFromJsonAsync<AuthResponse>(Json, cancellation));
        Assert.Equal(UserRole.Candidate, auth.Context.Role);
        Assert.Null(auth.Context.OrganizationId);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ExpireAccessToken(factory, auth));
        using var expired = await client.GetAsync("/api/v1/auth/sessions", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        client.DefaultRequestHeaders.Authorization = null;

        using var wrong = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(request.Email, CreatePassword()), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("application/problem+json", wrong.Content.Headers.ContentType?.MediaType);

        var attempt = new RefreshRequest(auth.RefreshToken);
        var requests = await Task.WhenAll(
            client.PostAsJsonAsync("/api/v1/auth/refresh", attempt, cancellation),
            client.PostAsJsonAsync("/api/v1/auth/refresh", attempt, cancellation));
        using var accepted = Assert.Single(requests, response => response.StatusCode == HttpStatusCode.OK);
        using var rejected = Assert.Single(requests, response => response.StatusCode == HttpStatusCode.Unauthorized);
        var renewed = Assert.IsType<AuthResponse>(await accepted.Content.ReadFromJsonAsync<AuthResponse>(Json, cancellation));
        Assert.False(string.Equals(auth.RefreshToken, renewed.RefreshToken, StringComparison.Ordinal));
        var error = await rejected.Content.ReadFromJsonAsync<JsonElement>(cancellation);
        Assert.Equal("refresh_reuse", error.GetProperty("code").GetString());

        SetAccessToken(client, renewed);
        using var revoked = await client.GetAsync("/api/v1/auth/sessions", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var reuse = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(renewed.RefreshToken), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
        var rows = await database.RefreshTokens.ToArrayAsync(cancellation);
        Assert.Equal(2, rows.Length);
        Assert.All(rows, row => Assert.Equal(64, row.Hash.Length));
        Assert.DoesNotContain(rows, row => row.Hash == auth.RefreshToken || row.Hash == renewed.RefreshToken);
        Assert.Single(await database.SecurityEvents.Where(row => row.Code == "refresh_reuse").ToArrayAsync(cancellation));

        client.DefaultRequestHeaders.Authorization = null;
        for (var attemptNumber = 0; attemptNumber < 4; attemptNumber++)
        {
            using var failed = await client.PostAsJsonAsync("/api/v1/auth/login",
                new LoginRequest(request.Email, CreatePassword()), cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        using var locked = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(request.Email, password), cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
    }

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable local PostgreSQL instance.")]
    public async Task StaffCannotSwitchToAnotherOrganizationAndLogoutAllRevokesAccess()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = Configure(application, postgres);
        await MigrateAsync(factory, cancellation);
        var password = CreatePassword();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync(password, cancellation);
        }

        using var client = factory.CreateClient();
        var first = await LoginAsync("hr@example.invalid");
        var second = await LoginAsync("second-hr@example.invalid");
        Assert.Equal(UserRole.Hr, first.Context.Role);
        Assert.NotEqual(first.Context.OrganizationId, second.Context.OrganizationId);
        Assert.Equal(UserRole.Candidate, (await LoginAsync("candidate@example.invalid")).Context.Role);
        Assert.Equal(UserRole.HiringManager, (await LoginAsync("manager@example.invalid")).Context.Role);
        Assert.Equal(UserRole.Interviewer, (await LoginAsync("interviewer@example.invalid")).Context.Role);
        Assert.Equal(UserRole.Admin, (await LoginAsync("admin@example.invalid")).Context.Role);
        SetAccessToken(client, first);
        using var forbidden = await client.PostAsJsonAsync("/api/v1/auth/switch-context",
            new SwitchContextRequest(second.Context.MembershipId), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var listed = await client.GetAsync("/api/v1/auth/sessions?page=1&pageSize=10", cancellation);
        listed.EnsureSuccessStatusCode();
        var page = Assert.IsType<PagedResult<SessionSummary>>(await listed.Content.ReadFromJsonAsync<PagedResult<SessionSummary>>(Json, cancellation));
        Assert.True(Assert.Single(page.Items).Current);
        Assert.Equal(1, page.Total);
        using var logout = await client.PostAsync("/api/v1/auth/logout-all", null, cancellation);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var revoked = await client.GetAsync("/api/v1/auth/sessions", cancellation);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        SetAccessToken(client, second);
        using var unaffected = await client.GetAsync("/api/v1/auth/sessions", cancellation);
        Assert.Equal(HttpStatusCode.OK, unaffected.StatusCode);

        async Task<AuthResponse> LoginAsync(string email)
        {
            using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password), cancellation);
            response.EnsureSuccessStatusCode();
            return Assert.IsType<AuthResponse>(await response.Content.ReadFromJsonAsync<AuthResponse>(Json, cancellation));
        }
    }

    private static WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> application, PostgresTestDatabase postgres)
    {
        var values = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = postgres.ConnectionString,
            ["Auth:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        };
        return application.WithWebHostBuilder(builder => builder.UseEnvironment("Testing")
            .ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(values)));
    }

    private static async Task MigrateAsync(WebApplicationFactory<Program> factory, CancellationToken cancellationToken)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SmartHireDbContext>().Database.MigrateAsync(cancellationToken);
    }

    private static void SetAccessToken(HttpClient client, AuthResponse response) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", response.AccessToken);

    private static string ExpireAccessToken(WebApplicationFactory<Program> factory, AuthResponse response)
    {
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        var handler = new JsonWebTokenHandler();
        var active = handler.ReadJsonWebToken(response.AccessToken);
        var now = DateTime.UtcNow;
        var key = new SymmetricSecurityKey(Convert.FromBase64String(configuration["Auth:SigningKey"]!));
        return handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = active.Issuer,
            Audience = active.Audiences.Single(),
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = active.Subject,
                [JwtRegisteredClaimNames.Sid] = active.GetClaim(JwtRegisteredClaimNames.Sid).Value
            },
            IssuedAt = now.AddMinutes(-10),
            NotBefore = now.AddMinutes(-10),
            Expires = now.AddMinutes(-1),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        });
    }

    private static string CreatePassword() => $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(20))}";
}
