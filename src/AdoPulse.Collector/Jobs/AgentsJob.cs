using AdoPulse.Core.Agents;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Agents in every pool, with whether each is busy: one AgentSnapshot per agent per run, for the
/// agents board (F-030) and its trends. Pools belong to the server (F-081): the job runs once per connection,
/// lists pools through every collection, and reads each pool's agents once (<see cref="ServerPools"/>). Each capture
/// is also added to the agent's current hour (<see cref="AgentHour"/>, F-084).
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
        var captured = new List<AgentSnapshot>();
        foreach (var serverPool in await ServerPools.ListAsync(context, cancellationToken))
        {
            var pool = serverPool.Pool;
            var agents = await ServerPools.ReadAsync(serverPool, collection => context.Client.GetAgentsAsync(collection, pool.Id, cancellationToken));
            foreach (var agent in agents.DistinctBy(agent => agent.Id))
            {
                var snapshot = new AgentSnapshot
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
                    OsDescription = Truncate(agent.OsDescription, AgentOs.MaxLength),
                    AgentOs = Truncate(agent.SystemCapabilities?.GetValueOrDefault("Agent.OS"), AgentOs.MaxLength),
                };
                context.Db.AgentSnapshots.Add(snapshot);
                captured.Add(snapshot);
                count++;
            }
        }
        await AddToHoursAsync(context, captured, cancellationToken);
        await context.Db.SaveChangesAsync(cancellationToken);
        return count;
    }

    /// <summary>Adds this capture to each agent's current hour, creating the hour on its first capture; the names follow the latest.</summary>
    private static async Task AddToHoursAsync(CollectorJobContext context, List<AgentSnapshot> captured, CancellationToken cancellationToken)
    {
        var hour = AgentHour.HourOf(context.Now);
        var hours = await context.Db.AgentHours
            .Where(row => row.ProfileId == context.Profile.Id && row.Hour == hour)
            .ToDictionaryAsync(row => (row.PoolId, row.AgentId), cancellationToken);
        foreach (var snapshot in captured)
        {
            if (!hours.TryGetValue((snapshot.PoolId, snapshot.AgentId), out var row))
            {
                row = new AgentHour
                {
                    ProfileId = context.Profile.Id,
                    PoolId = snapshot.PoolId,
                    PoolName = snapshot.PoolName,
                    AgentId = snapshot.AgentId,
                    AgentName = snapshot.AgentName,
                    Hour = hour,
                };
                context.Db.AgentHours.Add(row);
                hours[(snapshot.PoolId, snapshot.AgentId)] = row;
            }
            row.PoolName = snapshot.PoolName;
            row.AgentName = snapshot.AgentName;
            row.Captures++;
            if (!snapshot.Enabled)
            {
                row.Disabled++;
            }
            else if (snapshot.Status != "online")
            {
                row.Offline++;
            }
            else if (snapshot.Busy)
            {
                row.Busy++;
            }
            else
            {
                row.Idle++;
            }
        }
    }

    /// <summary>Server text is kept to the column's length rather than failing the whole run.</summary>
    private static string? Truncate(string? value, int length) =>
        value is null || value.Length <= length ? value : value[..length];
}
