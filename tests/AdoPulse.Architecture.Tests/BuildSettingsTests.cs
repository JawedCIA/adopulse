using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

public sealed class BuildSettingsTests
{
    private static readonly Dictionary<string, string> _requiredProperties = new(StringComparer.Ordinal)
    {
        ["TargetFramework"] = "net10.0",
        ["Nullable"] = "enable",
        ["ImplicitUsings"] = "enable",
        ["TreatWarningsAsErrors"] = "true",
        ["AnalysisLevel"] = "latest-recommended",
        ["Deterministic"] = "true",
        ["RestorePackagesWithLockFile"] = "true",
    };

    // Properties that would weaken or bypass the shared settings if a project set them.
    private static readonly string[] _forbiddenOverrides =
        [.. _requiredProperties.Keys, "TargetFrameworks", "NoWarn", "WarningsNotAsErrors", "LangVersion"];

    public static TheoryData<string, string> RequiredProperties =>
        new(_requiredProperties.Select(property => (property.Key, property.Value)));

    [Theory]
    [MemberData(nameof(RequiredProperties))]
    public void Directory_build_props_sets_required_properties(string property, string expected)
    {
        var props = XDocument.Load(Repository.PathOf("Directory.Build.props"));

        var values = props.Descendants(property).Select(element => element.Value.Trim()).ToList();

        Assert.Equal([expected], values);
    }

    [Fact]
    public void No_project_overrides_shared_build_properties()
    {
        var files = Repository.AllProjects()
            .Select(project => (Name: project.Name, Document: project.Document))
            .Append((Name: "tests/Directory.Build.props", Document: XDocument.Load(Repository.PathOf("tests/Directory.Build.props"))));

        var overrides = files
            .SelectMany(file => file.Document.Descendants()
                .Where(element => _forbiddenOverrides.Contains(element.Name.LocalName))
                .Select(element => $"{file.Name} sets {element.Name.LocalName}"))
            .ToList();

        Assert.Empty(overrides);
    }
}
