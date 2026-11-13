using System.Reflection;

namespace AdoPulse.Architecture.Tests;

/// <summary>Locates the repository and loads its project files.</summary>
internal static class Repository
{
    private static readonly Lazy<string> _root = new(FindRoot);

    public static string Root => _root.Value;

    public static string PathOf(string relativePath) => Path.Combine(Root, relativePath);

    public static IReadOnlyList<ProjectFile> SrcProjects() => LoadProjects("src");

    public static IReadOnlyList<ProjectFile> TestProjects() => LoadProjects("tests");

    public static IReadOnlyList<ProjectFile> AllProjects() => [.. SrcProjects(), .. TestProjects()];

    private static List<ProjectFile> LoadProjects(string folder)
    {
        var directory = PathOf(folder);
        if (!Directory.Exists(directory))
        {
            return [];
        }

        return Directory.EnumerateFiles(directory, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(ProjectFile.Load)
            .OrderBy(project => project.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsBuildOutput(string path)
    {
        var segments = path.Replace('\\', '/').Split('/');
        return segments.Contains("bin") || segments.Contains("obj");
    }

    private static string FindRoot()
    {
        var root = typeof(Repository).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .SingleOrDefault(attribute => attribute.Key == "RepositoryRoot")?.Value;

        if (string.IsNullOrEmpty(root) || !File.Exists(Path.Combine(root, "Directory.Build.props")))
        {
            throw new InvalidOperationException(
                $"Repository root not found. The RepositoryRoot assembly metadata is '{root}'.");
        }

        return root;
    }
}
