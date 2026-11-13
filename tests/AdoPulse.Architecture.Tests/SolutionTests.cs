using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

public sealed class SolutionTests
{
    private static readonly string[] _srcProjects =
        ["Api", "AzureDevOps", "Collector", "Core", "Data", "MockAdo"];

    [Fact]
    public void Solution_contains_exactly_the_expected_projects()
    {
        var expected = _srcProjects
            .Select(name => $"src/AdoPulse.{name}/AdoPulse.{name}.csproj")
            .Concat(_srcProjects.Select(name => $"tests/AdoPulse.{name}.Tests/AdoPulse.{name}.Tests.csproj"))
            .Append("tests/AdoPulse.Architecture.Tests/AdoPulse.Architecture.Tests.csproj")
            .Order(StringComparer.Ordinal);

        var actual = XDocument.Load(Repository.PathOf("AdoPulse.slnx"))
            .Descendants("Project")
            .Select(project => ((string?)project.Attribute("Path") ?? "").Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Every_project_file_on_disk_is_in_the_solution()
    {
        var inSolution = XDocument.Load(Repository.PathOf("AdoPulse.slnx"))
            .Descendants("Project")
            .Select(project => Path.GetFileNameWithoutExtension(((string?)project.Attribute("Path") ?? "").Replace('\\', '/')))
            .ToHashSet(StringComparer.Ordinal);

        var missing = Repository.AllProjects().Select(project => project.Name).Where(name => !inSolution.Contains(name));

        Assert.Empty(missing);
    }
}
