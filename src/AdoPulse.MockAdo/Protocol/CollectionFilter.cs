using Microsoft.Extensions.Options;

namespace AdoPulse.MockAdo.Protocol;

/// <summary>Rejects requests for a collection the mock does not serve. Names match case-insensitively.</summary>
public sealed class CollectionFilter(IOptions<MockAdoOptions> options) : IEndpointFilter
{
    private readonly HashSet<string> _collections = new(options.Value.Collections, StringComparer.OrdinalIgnoreCase);

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var collection = context.HttpContext.GetRouteValue("collection") as string ?? "";
        return _collections.Contains(collection)
            ? next(context)
            : ValueTask.FromResult<object?>(AdoErrors.CollectionNotFound(collection));
    }
}
