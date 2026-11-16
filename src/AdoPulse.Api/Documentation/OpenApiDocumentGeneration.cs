using System.Reflection;

namespace AdoPulse.Api.Documentation;

/// <summary>
/// Build-time OpenAPI generation (F-024) starts the app only to read its endpoints. This gives that run
/// a throwaway, offline setup: an in-memory database, keys in a temp folder, no collector, and
/// LocalAccounts mode, which maps every endpoint, so the document describes the whole API. A real start
/// never takes this path.
/// </summary>
public static class OpenApiDocumentGeneration
{
    /// <summary>True only inside the build-time document generator (GetDocument.Insider).</summary>
    public static bool IsRunning => Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    public static IReadOnlyDictionary<string, string?> Settings { get; } = new Dictionary<string, string?>
    {
        ["Database:Provider"] = "Sqlite",
        ["ConnectionStrings:AdoPulse"] = "Data Source=:memory:",
        ["Database:MigrateOnStartup"] = "true",
        ["DataProtection:KeysPath"] = Path.Combine(Path.GetTempPath(), "adopulse-openapi-keys"),
        ["Auth:Mode"] = "LocalAccounts",
        ["Collector:Mode"] = "Disabled",
    };
}
