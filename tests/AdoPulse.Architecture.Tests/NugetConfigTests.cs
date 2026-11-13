using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

public sealed class NugetConfigTests
{
    [Fact]
    public void Nuget_config_clears_sources_and_maps_every_package_to_one_source()
    {
        var config = XDocument.Load(Repository.PathOf("nuget.config")).Root!;
        var sources = config.Element("packageSources")?.Elements().ToList() ?? [];

        var added = sources.Where(element => element.Name.LocalName == "add").ToList();
        var mappings = config.Element("packageSourceMapping")?.Elements("packageSource").ToList() ?? [];

        Assert.Equal("clear", sources.FirstOrDefault()?.Name.LocalName);
        var source = Assert.Single(added);
        var mapping = Assert.Single(mappings);
        Assert.Equal((string?)source.Attribute("key"), (string?)mapping.Attribute("key"));
        Assert.Equal(["*"], mapping.Elements("package").Select(package => (string?)package.Attribute("pattern")));
    }
}
