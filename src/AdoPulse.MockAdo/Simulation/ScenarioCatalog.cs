using System.Reflection;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// The scenarios shipped inside the mock (Scenarios/*.json, embedded). Scenarios are looked up
/// by exact name in this list only; a name is never treated as a file path.
/// </summary>
public static class ScenarioCatalog
{
    private const string ResourcePrefix = "Scenarios/";
    private const string ResourceSuffix = ".json";

    private static readonly Assembly _assembly = typeof(ScenarioCatalog).Assembly;

    public static IReadOnlyList<string> Names { get; } = _assembly.GetManifestResourceNames()
        .Where(resource => resource.StartsWith(ResourcePrefix, StringComparison.Ordinal)
            && resource.EndsWith(ResourceSuffix, StringComparison.Ordinal))
        .Select(resource => resource[ResourcePrefix.Length..^ResourceSuffix.Length])
        .Order(StringComparer.Ordinal)
        .ToList();

    public static bool TryLoad(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ScenarioDefinition? scenario)
    {
        scenario = null;
        var match = Names.FirstOrDefault(known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
        if (match is null)
        {
            return false;
        }

        using var stream = _assembly.GetManifestResourceStream(ResourcePrefix + match + ResourceSuffix)!;
        using var reader = new StreamReader(stream);
        scenario = ScenarioLoader.Parse(reader.ReadToEnd());
        return true;
    }

    public static ScenarioDefinition Load(string name) =>
        TryLoad(name, out var scenario)
            ? scenario
            : throw new ArgumentException($"Unknown scenario '{name}'. Available: {string.Join(", ", Names)}.", nameof(name));
}
