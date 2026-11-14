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

    /// <summary>Job run time range in minutes: [minimum, maximum]. Default 3 to 15.</summary>
    public IReadOnlyList<int> JobMinutes { get; init; } = [3, 15];

    /// <summary>Chance per agent per hour of being disabled for a while. Default 0.</summary>
    public double AgentDisableChancePerHour { get; init; }
}
