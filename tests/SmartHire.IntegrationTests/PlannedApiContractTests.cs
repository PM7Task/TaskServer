using System.Text.Json;
using Xunit;

namespace SmartHire.IntegrationTests;

public sealed class PlannedApiContractTests
{
    [Fact]
    public void PlanningInventoryUsesVersionedBusinessRoutesAndDeclaresPathParameters()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "openapi-planned.json"));
        using var json = JsonDocument.Parse(stream);
        var routes = json.RootElement.GetProperty("paths");

        Assert.True(routes.TryGetProperty("/api/v1/auth/register", out _));
        Assert.True(routes.TryGetProperty("/api/v1/me/consents/{id}/revoke", out _));
        Assert.True(routes.TryGetProperty("/health/ready", out _));

        foreach (var route in routes.EnumerateObject())
        {
            var parameters = route.Name.Split('/')
                .Where(segment => segment.StartsWith('{') && segment.EndsWith('}'))
                .Select(segment => segment[1..^1])
                .Order(StringComparer.Ordinal);

            foreach (var method in route.Value.EnumerateObject())
            {
                var declared = method.Value.TryGetProperty("parameters", out var definitions)
                    ? definitions.EnumerateArray()
                        .Where(parameter => parameter.TryGetProperty("in", out var location) && location.GetString() == "path")
                        .Select(parameter =>
                        {
                            Assert.True(parameter.GetProperty("required").GetBoolean());
                            return parameter.GetProperty("name").GetString();
                        }).Order(StringComparer.Ordinal)
                    : Enumerable.Empty<string>().Order(StringComparer.Ordinal);

                Assert.Equal(parameters, declared);
            }
        }
    }
}
