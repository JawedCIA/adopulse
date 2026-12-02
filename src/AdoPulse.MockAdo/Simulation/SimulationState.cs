using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// An immutable snapshot of the simulated world. The engine publishes a new one after every
/// step, so readers always see a whole step, never half of one. <see cref="Pools"/> are the server's (F-081):
/// every collection lists the same pools, and every collection's jobs queue on them.
/// </summary>
public sealed record SimulationState(
    string ScenarioName,
    int Seed,
    DateTimeOffset StartTime,
    DateTimeOffset Now,
    long Step,
    TimeSpan StepDuration,
    ImmutableArray<CollectionState> Collections,
    ImmutableArray<PoolState> Pools,
    long NextRequestId = 1,
    int NextBuildId = 1)
{
    /// <summary>The scenario's chance per agent per hour of going offline; the agents are the server's.</summary>
    public double AgentOfflineChancePerHour { get; init; }

    /// <summary>The scenario's chance per agent per hour of being disabled.</summary>
    public double AgentDisableChancePerHour { get; init; }
}
