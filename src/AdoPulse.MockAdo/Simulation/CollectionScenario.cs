namespace AdoPulse.MockAdo.Simulation;

public sealed record CollectionScenario
{
    public required string Name { get; init; }

    public required IReadOnlyList<string> Projects { get; init; }

    public required IReadOnlyList<PoolScenario> Pools { get; init; }

    public required int DefinitionsPerProject { get; init; }

    public required int BuildsPerHour { get; init; }

    /// <summary>Completed builds to generate in the past when the scenario loads (used by F-013).</summary>
    public int HistoricalBuilds { get; init; }

    public required OutcomeRates Outcomes { get; init; }

    public required double AgentOfflineChancePerHour { get; init; }

    public required WorkItemScenario WorkItems { get; init; }
}
