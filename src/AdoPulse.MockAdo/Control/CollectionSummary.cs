using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Control;

public sealed record CollectionSummary(string Name, int Projects, int Pools, int Agents, int AgentsOnline)
{
    public static CollectionSummary From(CollectionState collection)
    {
        ArgumentNullException.ThrowIfNull(collection);
        var agents = collection.Pools.SelectMany(pool => pool.Agents).ToList();
        return new(collection.Name, collection.Projects.Length, collection.Pools.Length, agents.Count,
            agents.Count(agent => agent.Status == AgentStatus.Online));
    }
}
