using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartHire.Application.Common;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class PublicVacancyTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) }
    };

    public static bool DatabaseAvailable => PostgresTestDatabase.IsAvailable;

    [Fact(SkipUnless = nameof(DatabaseAvailable), Skip = "Requires Docker or a disposable PostgreSQL instance.")]
    public async Task AnonymousCatalogReturnsOnlyPublishedVacanciesAndSupportsBoundedSearch()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var postgres = await PostgresTestDatabase.StartAsync(cancellation);
        await using var application = new WebApplicationFactory<Program>();
        await using var factory = application.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Postgres"] = postgres.ConnectionString })));
        var now = DateTimeOffset.Parse("2026-12-01T09:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        var first = new Organization(Guid.NewGuid(), "Synthetic North", now);
        var second = new Organization(Guid.NewGuid(), "Synthetic South", now);
        var engineer = new Vacancy(Guid.NewGuid(), first.Id, "100% Data Engineer", "Almaty", EmploymentType.FullTime, now,
            new VacancyContent("Build analytics", ["SQL"], ["Review reports"], ["Data quality"], 400_000, 600_000, "KZT"));
        var qa = new Vacancy(Guid.NewGuid(), second.Id, "QA Engineer", "Astana", EmploymentType.Contract, now);
        var draft = new Vacancy(Guid.NewGuid(), first.Id, "Private Draft", "Almaty", EmploymentType.FullTime, now);
        var approved = new Vacancy(Guid.NewGuid(), second.Id, "Private Approved", "Astana", EmploymentType.Contract, now);
        Assert.Throws<InvalidOperationException>(() => draft.Publish(now));
        approved.Submit(now);
        approved.Approve(now);
        Publish(engineer, now, 3);
        Publish(qa, now, 4);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            await database.Database.MigrateAsync(cancellation);
            database.Organizations.AddRange(first, second);
            database.Set<Vacancy>().AddRange(engineer, qa, draft, approved);
            await database.SaveChangesAsync(cancellation);
        }

        using var client = factory.CreateClient();
        var recent = await client.GetFromJsonAsync<PagedResult<VacancySummary>>("/api/v1/public/vacancies?pageSize=1", Json, cancellation);
        Assert.NotNull(recent);
        Assert.Equal(2, recent.Total);
        Assert.Equal(qa.Id, Assert.Single(recent.Items).Id);

        var titlePage = await client.GetFromJsonAsync<PagedResult<VacancySummary>>(
            "/api/v1/public/vacancies?sort=title&page=2&pageSize=1", Json, cancellation);
        Assert.NotNull(titlePage);
        Assert.Equal(qa.Id, Assert.Single(titlePage.Items).Id);

        var filtered = await client.GetFromJsonAsync<PagedResult<VacancySummary>>(
            $"/api/v1/public/vacancies?location=ALM&employmentType=fullTime&search=%25&organizationId={first.Id}", Json, cancellation);
        Assert.NotNull(filtered);
        Assert.Equal("Synthetic North", Assert.Single(filtered.Items).CompanyName);
        var literal = await client.GetFromJsonAsync<PagedResult<VacancySummary>>(
            "/api/v1/public/vacancies?search=_", Json, cancellation);
        Assert.NotNull(literal);
        Assert.Empty(literal.Items);

        var card = await client.GetFromJsonAsync<JsonElement>($"/api/v1/public/vacancies/{engineer.Id}", cancellation);
        Assert.False(card.TryGetProperty("organizationId", out _));
        Assert.False(card.TryGetProperty("approvedAt", out _));
        Assert.False(card.TryGetProperty("ownerIds", out _));
        var detail = card.Deserialize<VacancyDetail>(Json);
        Assert.NotNull(detail);
        Assert.Equal(VacancyStatus.Published, detail.Status);
        Assert.Equal("SQL", Assert.Single(detail.Requirements));
        Assert.Equal(400_000, detail.SalaryMinMinor);
        Assert.Equal("KZT", detail.Currency);
        foreach (var hidden in new[] { draft.Id, approved.Id })
        {
            using var response = await client.GetAsync($"/api/v1/public/vacancies/{hidden}", cancellation);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var badSort = await client.GetAsync("/api/v1/public/vacancies?sort=ownerIds", cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, badSort.StatusCode);
        using var badEmploymentType = await client.GetAsync("/api/v1/public/vacancies?employmentType=0", cancellation);
        Assert.Equal(HttpStatusCode.BadRequest, badEmploymentType.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SmartHireDbContext>();
            var vacancy = await database.Set<Vacancy>().SingleAsync(row => row.Id == engineer.Id, cancellation);
            vacancy.Pause(now.AddMinutes(5));
            await database.SaveChangesAsync(cancellation);
        }

        using var pausedCard = await client.GetAsync($"/api/v1/public/vacancies/{engineer.Id}", cancellation);
        Assert.Equal(HttpStatusCode.NotFound, pausedCard.StatusCode);
        var available = await client.GetFromJsonAsync<PagedResult<VacancySummary>>("/api/v1/public/vacancies", Json, cancellation);
        Assert.NotNull(available);
        Assert.Equal(qa.Id, Assert.Single(available.Items).Id);
    }

    private static void Publish(Vacancy vacancy, DateTimeOffset start, int minutes)
    {
        vacancy.Submit(start.AddMinutes(1));
        vacancy.Approve(start.AddMinutes(2));
        vacancy.Publish(start.AddMinutes(minutes));
    }
}
