using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

/// <summary>An SDK-style MSBuild project file, read as XML.</summary>
internal sealed class ProjectFile
{
    private ProjectFile(string name, string path, XDocument document)
    {
        Name = name;
        Path = path;
        Document = document;
    }

    public string Name { get; }

    public string Path { get; }

    public XDocument Document { get; }

    public IReadOnlyList<string> ProjectReferences =>
        Document.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include"))
            .OfType<string>()
            .Select(NameFromPath)
            .ToList();

    public static ProjectFile Load(string path) =>
        new(NameFromPath(path), path, XDocument.Load(path));

    public static ProjectFile Parse(string name, string xml) =>
        new(name, $"{name}.csproj", XDocument.Parse(xml));

    private static string NameFromPath(string path) =>
        System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
}
