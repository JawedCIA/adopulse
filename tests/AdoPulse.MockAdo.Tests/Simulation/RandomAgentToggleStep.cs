using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Simulation;

/// <summary>
/// Test step that uses the seeded random source every step (so seeds matter) and rewrites every
/// agent's StatusChangedOn to the step time (so a partially applied step would be visible).
/// </summary>
internal sealed class RandomAgentToggleStep : ISimulationStep
{
    public SimulationState Apply(SimulationState state, SimulationRandom random) => state with
    {
        Collections = [.. state.Collections.Select(collection => collection with
        {
            Pools = [.. collection.Pools.Select(pool => pool with
            {
                Agents = [.. pool.Agents.Select(agent => agent with
                {
                    Enabled = random.Next(2) == 0 ? !agent.Enabled : agent.Enabled,
                    StatusChangedOn = state.Now,
                })],
            })],
        })],
    };
}
