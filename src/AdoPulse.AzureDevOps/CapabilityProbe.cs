using System.Text.Json;

namespace AdoPulse.AzureDevOps;

/// <summary>One probed area and its status: available, notPermitted, or notAvailable.</summary>
public sealed record ProbeAreaResult(string Area, string Status);

/// <summary>What the probe found. <see cref="Summary"/> is safe to show: it never holds a secret or a response body.</summary>
public sealed record ProbeReport(bool Succeeded, string Summary, IReadOnlyList<ProbeAreaResult> Areas, AdoErrorKind? Error);

/// <summary>
/// Calls one cheap endpoint per area in every collection and records what works. An area is available
/// only if every collection has it. A failed sign-in, a missing collection, or an unreachable server
/// fails the whole probe with a message that says which.
/// </summary>
public static class CapabilityProbe
{
    public const string Available = "available";
    public const string NotPermitted = "notPermitted";
    public const string NotAvailable = "notAvailable";

    // Later features add their areas here, each with a matching route in the mock. An area's path takes
    // the collection and the collection's first project (null when it has none); a null path means the
    // area cannot be checked in that collection, which leaves its status as it is.
    private static readonly (string Area, Func<string, string?, string?> Path)[] _areas =
    [
        ("core", (collection, _) => $"{Uri.EscapeDataString(collection)}/_apis/projects?{Uri.EscapeDataString("$top")}=1"),
        ("distributedTask", (collection, _) => $"{Uri.EscapeDataString(collection)}/_apis/distributedtask/pools"),
        // Builds are listed per project (F-032).
        ("build", (collection, project) => project is null
            ? null
            : $"{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_apis/build/builds?{Uri.EscapeDataString("$top")}=1"),
        // Work items through the project's work item types (F-040).
        ("workItems", (collection, project) => project is null
            ? null
            : $"{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_apis/wit/workitemtypes"),
        // Test runs through the first project's runs (F-042).
        ("test", (collection, project) => project is null
            ? null
            : $"{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_apis/test/runs?{Uri.EscapeDataString("$top")}=1"),
        // Git through the first project's repositories (F-043).
        ("git", (collection, project) => project is null
            ? null
            : $"{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_apis/git/repositories"),
        // Analytics OData through the first project's work item total (F-044).
        (Analytics, (collection, project) => project is null
            ? null
            : $"{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_odata/{AdoClient.ODataVersion}/WorkItems?$apply=aggregate($count as Count)"),
    ];

    /// <summary>The Analytics (OData) area: read through OData, with no api-version.</summary>
    public const string Analytics = "analytics";

    public static async Task<ProbeReport> RunAsync(AdoClient client, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(collections);

        var statuses = _areas.ToDictionary(area => area.Area, _ => Available, StringComparer.Ordinal);
        foreach (var collection in collections)
        {
            string? firstProject = null;
            foreach (var (area, path) in _areas)
            {
                if (path(collection, firstProject) is not { } target)
                {
                    continue;
                }
                try
                {
                    if (area == Analytics)
                    {
                        await client.GetODataAsync<JsonElement>(target, cancellationToken);
                        continue;
                    }
                    var body = await client.GetAsync<JsonElement>(target, cancellationToken);
                    if (area == "core")
                    {
                        firstProject = FirstProjectName(body);
                    }
                }
                catch (AdoException error) when (error.Kind == AdoErrorKind.Forbidden)
                {
                    statuses[area] = Worse(statuses[area], NotPermitted);
                }
                catch (AdoException error) when (area == Analytics && error.Kind == AdoErrorKind.InvalidResponse)
                {
                    // Analytics refusing even the simplest count is Analytics not working here, not a broken server.
                    statuses[area] = Worse(statuses[area], NotAvailable);
                }
                catch (AdoException error) when (error.Kind == AdoErrorKind.NotFound && area != "core")
                {
                    statuses[area] = Worse(statuses[area], NotAvailable);
                }
                catch (AdoException error) when (error.Kind == AdoErrorKind.NotFound)
                {
                    return Failed(AdoErrorKind.NotFound, $"Collection '{collection}' was not found.");
                }
                catch (AdoException error)
                {
                    return Failed(error.Kind, FailureSummary(error.Kind));
                }
            }
        }

        var areas = _areas.Select(area => new ProbeAreaResult(area.Area, statuses[area.Area])).ToList();
        var available = areas.Count(area => area.Status == Available);
        return new ProbeReport(true, $"Connected. {available} of {areas.Count} areas available.", areas, Error: null);
    }

    private static string? FirstProjectName(JsonElement body) =>
        body.ValueKind == JsonValueKind.Object
        && body.TryGetProperty("value", out var value)
        && value.ValueKind == JsonValueKind.Array
        && value.GetArrayLength() > 0
        && value[0].TryGetProperty("name", out var name)
        && name.ValueKind == JsonValueKind.String
            ? name.GetString()
            : null;

    private static ProbeReport Failed(AdoErrorKind kind, string summary) => new(false, summary, [], kind);

    // notPermitted outranks notAvailable: it is the one an administrator can fix.
    private static string Worse(string current, string found) =>
        current == NotPermitted || found == Available ? current : found;

    private static string FailureSummary(AdoErrorKind kind) => kind switch
    {
        AdoErrorKind.AuthFailed => "Sign-in to Azure DevOps failed. Check the account and its token or password.",
        AdoErrorKind.Unavailable => "Azure DevOps is not reachable right now. Check the base URL, or try again later.",
        AdoErrorKind.Timeout => "Azure DevOps did not answer in time. Try again later.",
        AdoErrorKind.TlsFailed => "The server's certificate is not trusted. Check the base URL or the trusted CA bundle.",
        AdoErrorKind.RateLimited => "Azure DevOps asked AdoPulse to slow down. Try again in a minute.",
        _ => "Azure DevOps sent an answer AdoPulse does not understand. Check the base URL.",
    };
}
