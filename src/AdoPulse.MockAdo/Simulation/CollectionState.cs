using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>One collection. <see cref="Settings"/> are its scenario values, which the steps read.</summary>
public sealed record CollectionState(
    string Name,
    CollectionScenario Settings,
    ImmutableArray<ProjectState> Projects,
    ImmutableArray<PoolState> Pools,
    ImmutableArray<DefinitionState> Definitions);
