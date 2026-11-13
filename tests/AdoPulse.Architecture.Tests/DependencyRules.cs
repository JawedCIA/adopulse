namespace AdoPulse.Architecture.Tests;

/// <summary>
/// The "Projects and dependency rules" table from docs/ARCHITECTURE.md.
/// Change both together.
/// </summary>
internal static class DependencyRules
{
    public const string Core = "AdoPulse.Core";
    public const string AzureDevOps = "AdoPulse.AzureDevOps";
    public const string Data = "AdoPulse.Data";
    public const string Collector = "AdoPulse.Collector";
    public const string Api = "AdoPulse.Api";
    public const string MockAdo = "AdoPulse.MockAdo";

    public static IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedSrcReferences { get; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [Core] = Allow(),
            [AzureDevOps] = Allow(Core),
            [Data] = Allow(Core),
            [Collector] = Allow(Core, AzureDevOps, Data),
            [Api] = Allow(Core, AzureDevOps, Data, Collector),
            [MockAdo] = Allow(),
        };

    private static HashSet<string> Allow(params string[] projects) => new(projects, StringComparer.Ordinal);
}
