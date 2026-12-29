using System.Xml.Linq;

namespace Frakeeper.UnitTests;

public sealed class ProjectBoundaryTests
{
    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application,Domain")]
    [InlineData("Api", "Application,Infrastructure")]
    public void Production_references_follow_layer_boundaries(string layer, string allowed)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Projects", $"Frakeeper.{layer}.csproj");
        var project = XDocument.Load(path);
        var allowedNames = allowed.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => $"Frakeeper.{name}").ToArray();

        foreach (var reference in project.Descendants("ProjectReference"))
        {
            var include = reference.Attribute("Include")!.Value.Replace('\\', '/');
            Assert.Contains(Path.GetFileNameWithoutExtension(include), allowedNames);
        }

        if (layer == "Domain")
        {
            Assert.Empty(project.Descendants("PackageReference"));
            Assert.Empty(project.Descendants("FrameworkReference"));
        }
    }
}
