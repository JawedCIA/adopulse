using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Control;

/// <summary>The server's agent pools in the control summary, counted once: every collection shares them (F-081).</summary>
public sealed record ServerSummary(int Pools, int Agents, int AgentsOnline)
{
    public static ServerSummary From(SimulationState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var agents = state.Pools.SelectMany(pool => pool.Agents).ToList();
        return new(state.Pools.Length, agents.Count, agents.Count(agent => agent.Status == AgentStatus.Online));
    }
}
