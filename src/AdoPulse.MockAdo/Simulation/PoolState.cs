using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>An agent pool with its agents and its job requests (queued, running, and recently finished).</summary>
public sealed record PoolState(
    int Id,
    string Name,
    Guid Scope,
    DateTimeOffset CreatedOn,
    ImmutableArray<AgentState> Agents,
    ImmutableArray<JobRequestState> Jobs);
