using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>
/// Rejects requests for a collection the loaded scenario does not have. Names match
/// case-insensitively. Collections come from the scenario, so switching scenarios switches them.
/// </summary>
public sealed class CollectionFilter(SimulationEngine engine) : IEndpointFilter
{
    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var collection = context.HttpContext.GetRouteValue("collection") as string ?? "";
        var known = engine.Current.Collections.Any(candidate =>
            string.Equals(candidate.Name, collection, StringComparison.OrdinalIgnoreCase));
        return known ? next(context) : ValueTask.FromResult<object?>(AdoErrors.CollectionNotFound(collection));
    }
}
