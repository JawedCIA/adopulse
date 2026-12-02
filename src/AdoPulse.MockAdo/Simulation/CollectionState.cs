using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// One collection. <see cref="Settings"/> are its scenario values, which the steps read. It has no pools of its
/// own: pools are the server's (<see cref="SimulationState.Pools"/>, F-081), and its definitions run on them.
/// </summary>
public sealed partial record CollectionState(
    string Name,
    CollectionScenario Settings,
    ImmutableArray<ProjectState> Projects,
    ImmutableArray<DefinitionState> Definitions)
{
    /// <summary>Completed builds by id, historical ones included (F-013). Queued and running builds live in the server pools' jobs.</summary>
    public ImmutableSortedDictionary<int, BuildState> CompletedBuilds { get; init; } = ImmutableSortedDictionary<int, BuildState>.Empty;
}
