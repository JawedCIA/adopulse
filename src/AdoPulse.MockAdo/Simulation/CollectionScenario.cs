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

    /// <summary>
    /// Whether the collection has the Analytics service (F-044). Default true, as Server 2020 and later install
    /// it for new collections; false makes the OData routes answer 404, so clients fall back to WIQL.
    /// </summary>
    public bool Analytics { get; init; } = true;

    /// <summary>Pull requests opened per hour across the collection (F-043). Default 3; 0 opens none.</summary>
    public double PullRequestsPerHour { get; init; } = 3;

    /// <summary>The environments every project deploys to (F-067), busiest first. Default Dev, Test, Production; empty for none.</summary>
    public IReadOnlyList<string> Environments { get; init; } = ["Dev", "Test", "Production"];

    /// <summary>Pushes per hour across the collection's repositories (F-050). Default 6; 0 makes none.</summary>
    public double PushesPerHour { get; init; } = 6;

    /// <summary>Projects stuck being created or deleted (F-051). Default none.</summary>
    public IReadOnlyList<PendingProjectScenario> PendingProjects { get; init; } = [];

    /// <summary>Chance per agent per hour of being disabled for a while. Default 0.</summary>
    public double AgentDisableChancePerHour { get; init; }
}
