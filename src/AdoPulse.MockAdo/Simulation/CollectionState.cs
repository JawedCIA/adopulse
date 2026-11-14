using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

public sealed record CollectionState(string Name, ImmutableArray<ProjectState> Projects, ImmutableArray<PoolState> Pools);
