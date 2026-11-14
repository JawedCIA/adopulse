using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

public sealed record PoolState(int Id, string Name, ImmutableArray<AgentState> Agents);
