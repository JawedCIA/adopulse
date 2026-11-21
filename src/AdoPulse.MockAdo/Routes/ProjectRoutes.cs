using System.Globalization;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Routes;

/// <summary>Projects (core area, api-version 7.0).</summary>
public static class ProjectRoutes
{
    // ProjectState values from the Learn definition. Simulated projects are wellFormed; a scenario's pending
    // projects (F-051) are listed only through stateFilter, by their own state or all.
    private static readonly string[] _projectStates =
        ["deleting", "new", "wellFormed", "createPending", "all", "unchanged", "deleted"];

    public static RouteGroupBuilder MapProjectRoutes(this RouteGroupBuilder collectionApis)
    {
        ArgumentNullException.ThrowIfNull(collectionApis);

        collectionApis.MapGet("/projects", (string collection, HttpContext context, SimulationEngine engine) =>
        {
            var request = context.Request;
            var stateFilter = request.Query.TryGetValue("stateFilter", out var states) ? states[0] ?? "" : "wellFormed";
            var state = _projectStates.FirstOrDefault(known => known.Equals(stateFilter, StringComparison.OrdinalIgnoreCase));
            if (state is null)
            {
                return AdoErrors.InvalidParameter($"The value '{stateFilter}' for stateFilter is not valid.");
            }

            var skip = 0;
            if (request.Query.TryGetValue("$skip", out var skipValues)
                && !int.TryParse(skipValues[0], NumberStyles.None, CultureInfo.InvariantCulture, out skip))
            {
                return AdoErrors.InvalidParameter($"The value '{skipValues[0]}' for $skip is not valid. Use a whole number of 0 or more.");
            }

            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";
            var current = DistributedTaskRoutes.Collection(engine, collection);
            var wellFormed = state is "wellFormed" or "all"
                ? current.Projects.Select(project => AdoMapper.Project(project, baseUrl, collection))
                : [];
            var pending = current.Settings.PendingProjects
                .Where(project => state == "all" || project.State == state)
                .Select(project => AdoMapper.PendingProject(project, baseUrl, collection, engine.Current.Now));
            return ListResult.Page(context, [.. wellFormed.Concat(pending).Skip(skip)]);
        });

        return collectionApis;
    }
}
