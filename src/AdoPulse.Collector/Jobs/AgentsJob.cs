using AdoPulse.Data;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Agents in every pool, with whether each is busy: one AgentSnapshot per agent per run, for the
/// agents board (F-030) and its trends. Pools belong to the server (F-081): the job runs once per connection,
/// lists pools through every collection, and reads each pool's agents once (<see cref="ServerPools"/>).
/// </summary>
public sealed class AgentsJob(IOptions<CollectorOptions> options) : ICollectorJob
{
    public const string JobName = "agents";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Agents;

    public bool ServerWide => true;

    public string? SkipReason(ConnectionProfile profile) => DistributedTaskAccess.SkipReason(profile);

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var count = 0;
        foreach (var serverPool in await ServerPools.ListAsync(context, cancellationToken))
        {
            var pool = serverPool.Pool;
            var agents = await ServerPools.ReadAsync(serverPool, collection => context.Client.GetAgentsAsync(collection, pool.Id, cancellationToken));
            foreach (var agent in agents.DistinctBy(agent => agent.Id))
            {
                context.Db.AgentSnapshots.Add(new AgentSnapshot
                {
                    ProfileId = context.Profile.Id,
                    PoolId = pool.Id,
                    PoolName = pool.Name ?? $"Pool {pool.Id}",
                    AgentId = agent.Id,
                    AgentName = agent.Name ?? $"Agent {agent.Id}",
                    Status = agent.Status ?? "unknown",
                    Enabled = agent.Enabled ?? false,
                    Busy = agent.AssignedRequest is not null,
                    Version = agent.Version ?? "",
                    CapturedAt = context.Now,
                    CurrentJobName = Truncate(agent.AssignedRequest?.Definition?.Name, 256),
                    CurrentRunName = Truncate(agent.AssignedRequest?.Owner?.Name, 256),
                    CurrentJobStartedAt = agent.AssignedRequest is { } job ? job.AssignTime ?? job.ReceiveTime ?? job.QueueTime : null,
                    LastJobResult = Truncate(agent.LastCompletedRequest?.Result, 32),
                    LastJobFinishedAt = agent.LastCompletedRequest?.FinishTime,
                    StatusChangedAt = agent.StatusChangedOn,
                });
                count++;
            }
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return count;
    }

    /// <summary>Server text is kept to the column's length rather than failing the whole run.</summary>
    private static string? Truncate(string? value, int length) =>
        value is null || value.Length <= length ? value : value[..length];
}
