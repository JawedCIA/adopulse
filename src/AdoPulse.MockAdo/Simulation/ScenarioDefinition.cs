namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A simulation scenario: what exists and how it behaves. Loaded from Scenarios/*.json through
/// <see cref="ScenarioLoader"/>, which rejects unknown properties and validates every value.
/// The format is the mock's own; it is not an Azure DevOps shape.
/// </summary>
public sealed record ScenarioDefinition
{
    public required string Name { get; init; }

    public required int Seed { get; init; }

    /// <summary>Length of one simulation step. State only ever changes in whole steps.</summary>
    public int StepSeconds { get; init; } = 5;

    public required IReadOnlyList<CollectionScenario> Collections { get; init; }

    /// <summary>
    /// The server's agent pools (F-081). On Azure DevOps Server pools belong to the server, not a collection, so
    /// every collection lists the same pools, agents, and job requests, and every collection's builds run on them.
    /// </summary>
    public required IReadOnlyList<PoolScenario> Pools { get; init; }

    /// <summary>Chance per agent per hour of going offline for a while (agents are the server's, F-081).</summary>
    public required double AgentOfflineChancePerHour { get; init; }

    /// <summary>Chance per agent per hour of being disabled for a while. Default 0.</summary>
    public double AgentDisableChancePerHour { get; init; }

    public required ChaosScenario Chaos { get; init; }
}
