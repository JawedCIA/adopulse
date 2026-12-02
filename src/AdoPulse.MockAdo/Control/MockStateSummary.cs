using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Control;

/// <summary>What GET /_mock/state and the other control endpoints return, for debugging.</summary>
public sealed record MockStateSummary(
    string Scenario,
    int Seed,
    DateTimeOffset StartTime,
    DateTimeOffset Now,
    long Step,
    ServerSummary Server,
    IReadOnlyList<CollectionSummary> Collections)
{
    public static MockStateSummary From(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new(state.ScenarioName, state.Seed, state.StartTime, state.Now, state.Step, ServerSummary.From(state),
            [.. state.Collections.Select(CollectionSummary.From)]);
    }
}
