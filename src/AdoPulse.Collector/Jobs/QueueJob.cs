using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Each pool's job requests (F-031): one QueueSnapshot per pool per run (jobs waiting for an agent and
/// jobs running), and one JobWait per job request the first time it is seen assigned to an agent.
/// The item count is snapshots written plus waits recorded. Pools and their job requests belong to the server
/// (F-081): the job runs once per connection and reads each pool once (<see cref="ServerPools"/>).
/// </summary>
public sealed class QueueJob(IOptions<CollectorOptions> options) : ICollectorJob
{
    public const string JobName = "queue";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Queue;

    public bool ServerWide => true;

    public string? SkipReason(ConnectionProfile profile) => DistributedTaskAccess.SkipReason(profile);

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var count = 0;
        foreach (var serverPool in await ServerPools.ListAsync(context, cancellationToken))
        {
            var pool = serverPool.Pool;
            var requests = await ServerPools.ReadAsync(serverPool, collection => context.Client.GetJobRequestsAsync(collection, pool.Id, cancellationToken));

            // Queued: no agent yet and not finished (a request cancelled before an agent took it has a finish time).
            var queued = requests.Where(r => r.AssignTime is null && r.FinishTime is null).ToList();
            var running = requests.Count(r => r.AssignTime is not null && r.FinishTime is null);
            context.Db.QueueSnapshots.Add(new QueueSnapshot
            {
                ProfileId = context.Profile.Id,
                PoolId = pool.Id,
                PoolName = pool.Name ?? $"Pool {pool.Id}",
                Queued = queued.Count,
                Running = running,
                OldestQueuedAt = queued.Min(r => r.QueueTime),
                CapturedAt = context.Now,
            });
            count++;

            var assigned = requests
                .Where(r => r.AssignTime is not null && r.QueueTime is not null)
                .DistinctBy(r => r.RequestId)
                .ToList();
            var ids = assigned.Select(r => r.RequestId).ToList();
            var known = await context.Db.JobWaits
                .Where(w => w.ProfileId == context.Profile.Id && w.PoolId == pool.Id && ids.Contains(w.RequestId))
                .Select(w => w.RequestId)
                .ToListAsync(cancellationToken);
            foreach (var request in assigned.Where(r => !known.Contains(r.RequestId)))
            {
                var queuedAt = request.QueueTime!.Value;
                var assignedAt = request.AssignTime!.Value;
                context.Db.JobWaits.Add(new JobWait
                {
                    ProfileId = context.Profile.Id,
                    PoolId = pool.Id,
                    RequestId = request.RequestId,
                    QueuedAt = queuedAt,
                    AssignedAt = assignedAt,
                    // Clocks on the server can put an assignment a moment before the queue time; that is no wait.
                    WaitSeconds = Math.Max(0, (assignedAt - queuedAt).TotalSeconds),
                    AgentId = request.ReservedAgent?.Id,
                    AgentName = request.ReservedAgent is null ? null : request.ReservedAgent.Name ?? $"Agent {request.ReservedAgent.Id}",
                });
                count++;
            }
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return count;
    }
}
