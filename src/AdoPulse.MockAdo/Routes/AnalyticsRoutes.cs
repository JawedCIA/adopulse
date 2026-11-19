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
public static class AnalyticsRoutes
{
    public static readonly IReadOnlyList<string> Versions = ["v1.0", "v2.0", "v3.0-preview", "v4.0-preview"];

    public const string CountByTypeAndState = "groupby((WorkItemType, State), aggregate($count as Count))";
    public const string Count = "aggregate($count as Count)";

    public static RouteGroupBuilder MapAnalyticsRoutes(this RouteGroupBuilder odata)
    {
        ArgumentNullException.ThrowIfNull(odata);
        odata.MapGet("/WorkItems", (string collection, string version, HttpContext context, SimulationEngine engine) =>
            WorkItems(context, collection, version, engine));
        return odata;
    }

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
