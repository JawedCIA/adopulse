using AdoPulse.Data;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Agents in every pool, with whether each is busy: one AgentSnapshot per agent per run, for the
/// agents board (F-030) and its trends.
/// </summary>
public sealed class AgentsJob(IOptions<CollectorOptions> options) : ICollectorJob
{
    public const string JobName = "agents";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Agents;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "distributedTask")?.Status switch
        {
            "notPermitted" => "Agents and pools are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Agents and pools are not available on this server (from the last Test connection).",
            _ => null,
        };
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var count = 0;
        foreach (var pool in await context.Client.GetPoolsAsync(context.Collection, cancellationToken))
        {
            foreach (var agent in await context.Client.GetAgentsAsync(context.Collection, pool.Id, cancellationToken))
            {
                context.Db.AgentSnapshots.Add(new AgentSnapshot
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    PoolId = pool.Id,
                    PoolName = pool.Name ?? $"Pool {pool.Id}",
                    AgentId = agent.Id,
                    AgentName = agent.Name ?? $"Agent {agent.Id}",
                    Status = agent.Status ?? "unknown",
                    Enabled = agent.Enabled ?? false,
                    Busy = agent.AssignedRequest is not null,
                    Version = agent.Version ?? "",
                    CapturedAt = context.Now,
                });
                count++;
            }
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return count;
    }
}
