using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>
/// Analytics OData (F-044): the project-scoped WorkItems entity set, current state of each work item, with
/// only the aggregations AdoPulse sends. Sources (Microsoft Learn, Azure DevOps Server 2022):
/// OData API versioning (v1.0, v2.0, v3.0-preview, v4.0-preview; 410 for anything else),
/// OData query guidelines (project-scoped URL, error body {"error":{"code","message"}} with 400),
/// Aggregate work tracking data using Analytics (groupby((WorkItemType, State), aggregate($count as Count))).
/// https://learn.microsoft.com/en-us/azure/devops/report/extend-analytics/aggregated-data-analytics?view=azure-devops-2022
/// </summary>
public static partial class AnalyticsRoutes
{
    public static readonly IReadOnlyList<string> Versions = ["v1.0", "v2.0", "v3.0-preview", "v4.0-preview"];

    public const string CountByTypeAndState = "groupby((WorkItemType, State), aggregate($count as Count))";
    public const string Count = "aggregate($count as Count)";

    public static RouteGroupBuilder MapAnalyticsRoutes(this RouteGroupBuilder odata)
    {
        ArgumentNullException.ThrowIfNull(odata);
        odata.MapGet("/WorkItems", (string collection, string version, HttpContext context, SimulationEngine engine) =>
            WorkItems(context, collection, version, engine));
        odata.MapGet("/TestResultsDaily", (string collection, string version, HttpContext context, SimulationEngine engine) =>
            TestResultsDaily(context, collection, version, engine));
        return odata;
    }

    /// <summary>Learn: "Analytics for Azure DevOps testing is supported with v3.0-preview and v4.0-preview versions."</summary>
    public static readonly IReadOnlyList<string> TestVersions = ["v3.0-preview", "v4.0-preview"];

    [System.Text.RegularExpressions.GeneratedRegex(@"DateSK ge (\d{8})\)")]
    private static partial System.Text.RegularExpressions.Regex SinceDateSk();

    /// <summary>
    /// Flaky tests (F-042): TestResultsDaily for the project's build pipelines since a day, grouped by pipeline and
    /// test, kept where a test both passed and failed. Only <see cref="TestRunCatalog.FlakyApply"/> is served.
    /// Source: Microsoft Learn, Test Analytics entity reference and test sample reports (Server 2022).
    /// https://learn.microsoft.com/en-us/azure/devops/report/analytics/entity-reference-test-plans?view=azure-devops-2022
    /// </summary>
    private static IResult TestResultsDaily(HttpContext context, string collection, string version, SimulationEngine engine)
    {
        if (!Versions.Contains(version, StringComparer.Ordinal))
        {
            return Gone(version);
        }
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        if (!target.Settings.Analytics)
        {
            return AdoErrors.RouteNotFound();
        }
        if (!TestVersions.Contains(version, StringComparer.Ordinal))
        {
            return ODataError($"The entity set 'TestResultsDaily' is not available in OData {version}. Test analytics needs v3.0-preview or v4.0-preview.");
        }
        var query = context.Request.Query;
        var apply = query["$apply"].ToString().Trim();
        var since = SinceDateSk().Match(apply);
        if (query.Keys.Any(key => key.StartsWith('$') && key != "$apply") || !since.Success || apply != TestRunCatalog.FlakyApply(since.Groups[1].Value)
            || !DateTime.TryParseExact(since.Groups[1].Value, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var sinceDay))
        {
            return ODataError("The mock serves only TestResultsDaily?$apply=" + TestRunCatalog.FlakyApply("{yyyyMMdd}") + ".");
        }

        var project = (ProjectState)context.Items[ProjectFilter.ItemKey]!;
        var results = target.CompletedBuilds.Values
            .Where(build => build.ProjectId == project.Id && build.FinishTime is { } finish && finish.UtcDateTime.Date >= sinceDay.Date)
            .Select(build => TestRunCatalog.For(target, build))
            .OfType<TestRunResult>()
            .SelectMany(run => run.Results.Select(result => (Pipeline: run.Build.DefinitionName, result.Test, result.Passed)));
        var rows = new JsonArray();
        foreach (var group in results
            .GroupBy(result => (result.Pipeline, result.Test.Name, result.Test.Container))
            .Select(group => (group.Key, Pass: group.Count(result => result.Passed), Fail: group.Count(result => !result.Passed)))
            .Where(group => group.Pass > 0 && group.Fail > 0)
            .OrderBy(group => group.Key.Pipeline, StringComparer.Ordinal).ThenBy(group => group.Key.Name, StringComparer.Ordinal))
        {
            rows.Add(new JsonObject
            {
                ["Pipeline"] = new JsonObject { ["PipelineName"] = group.Key.Pipeline },
                ["Test"] = new JsonObject { ["TestName"] = group.Key.Name, ["ContainerName"] = group.Key.Container },
                ["ResultCount"] = group.Pass + group.Fail,
                ["ResultPassCount"] = group.Pass,
                ["ResultFailCount"] = group.Fail,
                // Azure DevOps' own flaky marks are a Services feature; the mock never records any (an open question).
                ["ResultFlakyCount"] = 0,
            });
        }
        var request = context.Request;
        var body = new JsonObject
        {
            ["@odata.context"] = $"{request.Scheme}://{request.Host}{request.PathBase}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project.Name)}/_odata/{version}/$metadata#TestResultsDaily",
            ["value"] = rows,
        };
        return Results.Text(body.ToJsonString(), "application/json; odata.metadata=minimal");
    }

    private static IResult Gone(string version) =>
        Results.Text(
            $"The {version} OData endpoint for Analytics is not supported. Information on the latest recommended version is available here: https://go.microsoft.com/fwlink/?linkid=856818",
            "text/plain", statusCode: StatusCodes.Status410Gone);

    private static IResult WorkItems(HttpContext context, string collection, string version, SimulationEngine engine)
    {
        if (!Versions.Contains(version, StringComparer.Ordinal))
        {
            // Learn gives this message for a deprecated or unsupported version, with HTTP 410.
            return Results.Text(
                $"The {version} OData endpoint for Analytics is not supported. Information on the latest recommended version is available here: https://go.microsoft.com/fwlink/?linkid=856818",
                "text/plain", statusCode: StatusCodes.Status410Gone);
        }
        var state = engine.Current;
        var target = state.Collections.First(candidate => string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        if (!target.Settings.Analytics)
        {
            // What a server without Analytics answers is not documented: an open question in docs/MOCK-ADO.md.
            return AdoErrors.RouteNotFound();
        }

        var query = context.Request.Query;
        var apply = query["$apply"].ToString().Trim();
        // Any other system query option ($filter, $select, ...) is outside what the mock serves; OData ignores
        // custom options that do not start with $.
        var otherOptions = query.Keys.Any(key => key.StartsWith('$') && key != "$apply");
        if (otherOptions || (apply != CountByTypeAndState && apply != Count))
        {
            return ODataError(
                $"The mock serves only $apply={CountByTypeAndState} and $apply={Count} on WorkItems.");
        }

        var project = (ProjectState)context.Items[ProjectFilter.ItemKey]!;
        var items = target.WorkItems.Items.Where(item => item.ProjectId == project.Id).ToList();
        var rows = new JsonArray();
        if (apply == Count)
        {
            rows.Add(new JsonObject { ["Count"] = items.Count });
        }
        else
        {
            foreach (var group in items.GroupBy(item => (item.Type, item.State)).OrderBy(group => group.Key.Type, StringComparer.Ordinal).ThenBy(group => group.Key.State, StringComparer.Ordinal))
            {
                rows.Add(new JsonObject { ["WorkItemType"] = group.Key.Type, ["State"] = group.Key.State, ["Count"] = group.Count() });
            }
        }
        var request = context.Request;
        var body = new JsonObject
        {
            ["@odata.context"] = $"{request.Scheme}://{request.Host}{request.PathBase}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project.Name)}/_odata/{version}/$metadata#WorkItems",
            ["value"] = rows,
        };
        return Results.Text(body.ToJsonString(), "application/json; odata.metadata=minimal");
    }

    /// <summary>The error body Learn's query guidelines show for a query Analytics refuses, with 400.</summary>
    private static IResult ODataError(string message) =>
        Results.Text(
            new JsonObject { ["error"] = new JsonObject { ["code"] = "0", ["message"] = message } }.ToJsonString(),
            "application/json", statusCode: StatusCodes.Status400BadRequest);
}
