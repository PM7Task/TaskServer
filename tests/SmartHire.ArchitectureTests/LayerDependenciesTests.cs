using System.Xml.Linq;
using Xunit;

namespace SmartHire.ArchitectureTests;

public sealed class LayerDependenciesTests
{
    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "SmartHire.Domain")]
    [InlineData("Infrastructure", "SmartHire.Application")]
    [InlineData("Api", "SmartHire.Application,SmartHire.Infrastructure")]
    public void ProjectReferencesOnlyPointToApprovedLayers(string layer, string allowedLayers)
    {
        var projectPath = Path.Combine(AppContext.BaseDirectory, "ProjectReferences", $"SmartHire.{layer}.csproj");
        var project = XDocument.Load(projectPath);
        var expected = allowedLayers.Split(',', StringSplitOptions.RemoveEmptyEntries);
        var actual = project.Descendants("ProjectReference")
            .Select(reference => (string?)reference.Attribute("Include"))
            .Select(Path.GetFileNameWithoutExtension)
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void DomainHasNoFrameworkOrPackageReferences()
    {
        var projectPath = Path.Combine(AppContext.BaseDirectory, "ProjectReferences", "SmartHire.Domain.csproj");
        var project = XDocument.Load(projectPath);

        Assert.Equal("Microsoft.NET.Sdk", (string?)project.Root?.Attribute("Sdk"));
        Assert.Empty(project.Descendants("FrameworkReference"));
        Assert.Empty(project.Descendants("PackageReference"));
    }
}
