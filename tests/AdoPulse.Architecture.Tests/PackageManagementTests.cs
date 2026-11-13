using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

public sealed class PackageManagementTests
{
    [Fact]
    public void Directory_packages_props_enables_central_package_management()
    {
        var props = XDocument.Load(Repository.PathOf("Directory.Packages.props"));

        var values = props.Descendants("ManagePackageVersionsCentrally").Select(element => element.Value.Trim());

        Assert.Equal(["true"], values);
    }

    [Fact]
    public void No_project_sets_a_package_version()
    {
        var files = Repository.AllProjects()
            .Select(project => (Name: project.Name, Document: project.Document))
            .Append((Name: "Directory.Build.props", Document: XDocument.Load(Repository.PathOf("Directory.Build.props"))))
            .Append((Name: "tests/Directory.Build.props", Document: XDocument.Load(Repository.PathOf("tests/Directory.Build.props"))));

        var versioned = files
            .SelectMany(file => file.Document.Descendants("PackageReference")
                .Where(SetsVersion)
                .Select(reference => $"{file.Name} sets a version for {(string?)reference.Attribute("Include")}"))
            .ToList();

        Assert.Empty(versioned);
    }

    [Fact]
    public void Every_project_has_a_lock_file()
    {
        var projects = Repository.AllProjects();
        Assert.NotEmpty(projects);

        var missing = projects
            .Where(project => !File.Exists(Path.Combine(Path.GetDirectoryName(project.Path)!, "packages.lock.json")))
            .Select(project => project.Name);

        Assert.Empty(missing);
    }

    private static bool SetsVersion(XElement reference) =>
        reference.Attribute("Version") is not null
        || reference.Attribute("VersionOverride") is not null
        || reference.Element("Version") is not null
        || reference.Element("VersionOverride") is not null;
}
