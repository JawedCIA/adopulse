namespace AdoPulse.MockAdo.Simulation;

/// <summary>Failure injection settings (applied by F-015). All rates are 0 to 1.</summary>
public sealed record ChaosScenario
{
    /// <summary>Added latency range in milliseconds: [minimum, maximum].</summary>
    public required IReadOnlyList<int> LatencyMs { get; init; }

    public required double ErrorRate { get; init; }

    public required double RateLimitRate { get; init; }

    public double DropRate { get; init; }
}
