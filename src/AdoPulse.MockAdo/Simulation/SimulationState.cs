using System.Collections.Immutable;

namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// An immutable snapshot of the simulated world. The engine publishes a new one after every
/// step, so readers always see a whole step, never half of one.
/// </summary>
public sealed record SimulationState(
    string ScenarioName,
    int Seed,
    DateTimeOffset StartTime,
    DateTimeOffset Now,
    long Step,
    TimeSpan StepDuration,
    ImmutableArray<CollectionState> Collections,
    long NextRequestId = 1,
    int NextBuildId = 1);
