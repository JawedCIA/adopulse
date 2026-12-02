using System.Collections.Immutable;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Rest;

/// <summary>
/// Where build resources live: the mock's base URL, the collection as the client named it, and the project, with the
/// server's pools from the same snapshot (builds of every collection run on them, F-081).
/// </summary>
public sealed record BuildScope(string BaseUrl, string CollectionName, CollectionState Collection, ProjectState Project,
    ImmutableArray<PoolState> Pools)
{
    public string ProjectApis => $"{BaseUrl}/{Uri.EscapeDataString(CollectionName)}/{Project.Id}/_apis";
}
