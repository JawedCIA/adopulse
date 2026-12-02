using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>Build definitions, builds, and build timelines (build area, api-version 7.0), all project-scoped.</summary>
public static class BuildRoutes
{
    private static readonly string[] _definitionOrders =
        ["none", "lastModifiedAscending", "lastModifiedDescending", "definitionNameAscending", "definitionNameDescending"];

    public static RouteGroupBuilder MapBuildRoutes(this RouteGroupBuilder projectApis)
    {
        ArgumentNullException.ThrowIfNull(projectApis);

        projectApis.MapGet("/build/definitions", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var scope = Scope(context, engine.Current, collection);
            var query = context.Request.Query;

            var definitions = scope.Collection.Definitions.Where(definition => definition.ProjectId == scope.Project.Id);
            if (Value(query, "definitionIds") is { } idList)
            {
                if (BuildQuery.IdSet(idList) is not { } ids)
                {
                    return AdoErrors.InvalidParameter($"The value '{idList}' for definitionIds is not valid. Use a comma-separated list of definition ids.");
                }
                definitions = definitions.Where(definition => ids.Contains(definition.Id));
            }
            if (Value(query, "name") is { } name)
            {
                definitions = definitions.Where(definition => MatchesPattern(definition.Name, name));
            }

            var order = Value(query, "queryOrder") ?? "none";
            if (!_definitionOrders.Contains(order, StringComparer.OrdinalIgnoreCase))
            {
                return AdoErrors.InvalidParameter($"The value '{order}' for queryOrder is not valid.");
            }
            definitions = Ordered(definitions, order);

            return ListResult.Page(context, [.. definitions.Select(definition => BuildMapper.Definition(definition, scope))]);
        });

        projectApis.MapGet("/build/builds", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            if (BuildQuery.Parse(context.Request.Query, out var error) is not { } query)
            {
                return error!;
            }

            var scope = Scope(context, engine.Current, collection);
            var (page, next) = query.Run(Builds(scope));
            if (next is not null)
            {
                context.Response.Headers[ListResult.ContinuationHeader] = next;
            }
            var builds = page.Select(build => BuildMapper.Build(build, scope)).ToList();
            return Results.Json(new ListEnvelope<Build>(builds.Count, builds));
        });

        projectApis.MapGet("/build/builds/{buildId}", (string collection, string buildId, HttpContext context, SimulationEngine engine) =>
        {
            var scope = Scope(context, engine.Current, collection);
            return FindBuild(scope, buildId) is { } build
                ? Results.Json(BuildMapper.Build(build, scope))
                : AdoErrors.BuildNotFound(buildId);
        });

        // changeId and planId are accepted and ignored: every read returns the whole timeline.
        projectApis.MapGet("/build/builds/{buildId}/timeline", (string collection, string buildId, HttpContext context, SimulationEngine engine) =>
            Timeline(context, engine.Current, collection, buildId, timelineId: null));

        projectApis.MapGet("/build/builds/{buildId}/timeline/{timelineId}",
            (string collection, string buildId, string timelineId, HttpContext context, SimulationEngine engine) =>
                Timeline(context, engine.Current, collection, buildId, timelineId));

        return projectApis;
    }

    private static IResult Timeline(HttpContext context, SimulationState state, string collection, string buildId, string? timelineId)
    {
        var scope = Scope(context, state, collection);
        if (FindBuild(scope, buildId) is not { } build)
        {
            return AdoErrors.BuildNotFound(buildId);
        }
        if (timelineId is not null && !(Guid.TryParse(timelineId, out var id) && id == build.PlanId))
        {
            return AdoErrors.TimelineNotFound(timelineId);
        }
        return Results.Json(BuildMapper.Timeline(build, scope, state.Now));
    }

    // One snapshot per request, so every build in a response comes from the same step.
    private static BuildScope Scope(HttpContext context, SimulationState state, string collection)
    {
        var request = context.Request;
        var project = (ProjectState)context.Items[ProjectFilter.ItemKey]!;
        var collectionState = state.Collections.First(candidate =>
            string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        return new BuildScope($"{request.Scheme}://{request.Host}{request.PathBase}", collection, collectionState, project, state.Pools);
    }

    /// <summary>Completed builds, then the queued and running ones, which live in the server pools' jobs.</summary>
    private static IEnumerable<BuildState> Builds(BuildScope scope) =>
        BuildCatalog.All(scope.Collection, scope.Pools).Where(build => build.ProjectId == scope.Project.Id);

    // A non-numeric id, or a build of another project, is not found.
    private static BuildState? FindBuild(BuildScope scope, string buildId) =>
        int.TryParse(buildId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
        && BuildCatalog.TryFind(scope.Collection, scope.Pools, id, out var build)
        && build.ProjectId == scope.Project.Id
            ? build
            : null;

    // Definitions have no modification history (all are revision 1), so lastModified orders fall back to id order.
    private static IEnumerable<DefinitionState> Ordered(IEnumerable<DefinitionState> definitions, string order) =>
        order.ToUpperInvariant() switch
        {
            "DEFINITIONNAMEASCENDING" => definitions.OrderBy(definition => definition.Name, StringComparer.OrdinalIgnoreCase),
            "DEFINITIONNAMEDESCENDING" => definitions.OrderByDescending(definition => definition.Name, StringComparer.OrdinalIgnoreCase),
            "LASTMODIFIEDDESCENDING" => definitions.OrderByDescending(definition => definition.Id),
            _ => definitions.OrderBy(definition => definition.Id),
        };

    /// <summary>Case-insensitive name match where <c>*</c> stands for any run of characters.</summary>
    internal static bool MatchesPattern(string name, string pattern)
    {
        var parts = pattern.Split('*');
        if (parts.Length == 1)
        {
            return string.Equals(name, pattern, StringComparison.OrdinalIgnoreCase);
        }
        if (!name.StartsWith(parts[0], StringComparison.OrdinalIgnoreCase)
            || !name.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase)
            || name.Length < parts[0].Length + parts[^1].Length)
        {
            return false;
        }

        var position = parts[0].Length;
        var end = name.Length - parts[^1].Length;
        foreach (var part in parts[1..^1])
        {
            var found = name.IndexOf(part, position, end - position, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return false;
            }
            position = found + part.Length;
        }
        return true;
    }

    private static string? Value(IQueryCollection query, string name) =>
        query.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;
}
