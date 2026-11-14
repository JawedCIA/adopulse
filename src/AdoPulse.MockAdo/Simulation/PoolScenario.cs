namespace AdoPulse.MockAdo.Simulation;

public sealed record PoolScenario
{
    public required string Name { get; init; }

    public required int Agents { get; init; }

    /// <summary>Agent versions to spread across the pool; more than one gives version drift.</summary>
    public required IReadOnlyList<string> Versions { get; init; }

    /// <summary>Reported as the agents' osDescription. Default "Linux".</summary>
    public string OsDescription { get; init; } = "Linux";
}
