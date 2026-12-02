using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Control;

/// <summary>One collection in the control summary. Pools are the server's (F-081), so they are in <see cref="ServerSummary"/>.</summary>
public sealed record CollectionSummary(string Name, int Projects)
{
    public static CollectionSummary From(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        return new(collection.Name, collection.Projects.Length);
    }
}
