namespace AdoPulse.MockAdo.Simulation;

/// <summary>Share of completed builds per result. The four rates must sum to 1.</summary>
public sealed record OutcomeRates
{
    public required double Succeeded { get; init; }

    public required double PartiallySucceeded { get; init; }

    public required double Failed { get; init; }

    public required double Canceled { get; init; }
}
