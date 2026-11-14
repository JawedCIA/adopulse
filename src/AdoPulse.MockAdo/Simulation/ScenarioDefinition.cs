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

    public required ChaosScenario Chaos { get; init; }
}
