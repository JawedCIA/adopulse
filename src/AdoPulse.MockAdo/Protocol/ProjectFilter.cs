using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Resolves {project} in project-scoped routes by name (case-insensitive) or id, like ADO.
/// Unknown projects get the ADO-style 404. The resolved project is stored for the handler.
/// </summary>
public sealed class ProjectFilter(SimulationEngine engine) : IEndpointFilter
{
    public const string ItemKey = "AdoPulse.Project";

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var collectionName = http.GetRouteValue("collection") as string ?? "";
        var key = http.GetRouteValue("project") as string ?? "";
        var collection = engine.Current.Collections
            .FirstOrDefault(candidate => string.Equals(candidate.Name, collectionName, StringComparison.OrdinalIgnoreCase));
        var project = collection?.Projects.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, key, StringComparison.OrdinalIgnoreCase)
            || (Guid.TryParse(key, out var id) && candidate.Id == id));

        if (project is null)
        {
            return ValueTask.FromResult<object?>(AdoErrors.ProjectNotFound(key));
        }
        http.Items[ItemKey] = project;
        return next(context);
    }
}
