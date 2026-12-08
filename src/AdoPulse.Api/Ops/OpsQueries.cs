using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Core.Agents;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// Reads the Ops board's data. Pools belong to the server, not a collection (F-081): the agents and queue jobs
/// read them once per connection, so pools, agents, and the queue are one picture per connection, with one
/// freshness entry (collection null). "Latest" means the most recent capture time for a profile: the agents job
/// writes every agent of a run with the same time, so that capture is one consistent picture.
/// </summary>
public sealed class OpsQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public async Task<PoolsResponse> PoolsAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var (freshness, asOf) = await AgentFreshnessAsync(profile, cancellationToken);
        if (asOf is null)
        {
            return new PoolsResponse(profile.Id, freshness, []);
        }

        var agents = await Latest(profile.Id, asOf.Value).ToListAsync(cancellationToken);
        var pools = agents
            .GroupBy(agent => (agent.PoolId, agent.PoolName))
            .Select(pool =>
            {
                var baseline = VersionDrift.Baseline(pool.Select(agent => agent.Version));
                return new PoolSummary(
                    pool.Key.PoolId,
                    pool.Key.PoolName,
                    Total: pool.Count(),
                    Online: pool.Count(agent => agent.Status == "online"),
                    Offline: pool.Count(agent => agent.Status != "online"),
                    Busy: pool.Count(agent => agent.Busy),
                    Idle: pool.Count(agent => agent.Status == "online" && agent.Enabled && !agent.Busy),
                    Disabled: pool.Count(agent => !agent.Enabled),
                    BaselineVersion: baseline,
                    DriftedAgents: pool.Count(agent => VersionDrift.Compare(agent.Version, baseline) is not null));
            })
            .OrderBy(pool => pool.PoolName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new PoolsResponse(profile.Id, freshness, pools);
    }

    public async Task<AgentsResponse> AgentsAsync(ConnectionProfile profile, int poolId, CancellationToken cancellationToken)
    {
        var asOf = await LatestCaptureAsync(profile.Id, cancellationToken);
        var snapshots = asOf is null
            ? []
            : await Latest(profile.Id, asOf.Value).Where(agent => agent.PoolId == poolId).ToListAsync(cancellationToken);
        var baseline = VersionDrift.Baseline(snapshots.Select(agent => agent.Version));
        var agents = snapshots
            .OrderBy(agent => agent.AgentName, StringComparer.OrdinalIgnoreCase)
            .Select(agent => new AgentSummary(
                agent.AgentId, agent.AgentName, agent.Status, agent.Enabled, agent.Busy, agent.Version, agent.CapturedAt,
                agent.CurrentJobName, agent.CurrentRunName, agent.CurrentJobStartedAt,
                agent.LastJobResult, agent.LastJobFinishedAt, agent.StatusChangedAt,
                VersionDrift.Compare(agent.Version, baseline),
                AgentOs.FamilyOf(agent.AgentOs, agent.OsDescription), agent.OsDescription))
            .ToList();
        return new AgentsResponse(profile.Id, poolId, asOf, baseline, agents);
    }

    public async Task<AllAgentsResponse> AllAgentsAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var (freshness, asOf) = await AgentFreshnessAsync(profile, cancellationToken);
        var agents = new List<PooledAgentSummary>();
        if (asOf is not null)
        {
            var snapshots = await Latest(profile.Id, asOf.Value).ToListAsync(cancellationToken);
            foreach (var pool in snapshots.GroupBy(agent => agent.PoolId))
            {
                var baseline = VersionDrift.Baseline(pool.Select(agent => agent.Version));
                agents.AddRange(pool.Select(agent => new PooledAgentSummary(
                    agent.PoolId, agent.PoolName,
                    agent.AgentId, agent.AgentName, agent.Status, agent.Enabled, agent.Busy, agent.Version, agent.CapturedAt,
                    agent.CurrentJobName, agent.CurrentRunName, agent.CurrentJobStartedAt,
                    agent.LastJobResult, agent.LastJobFinishedAt, agent.StatusChangedAt,
                    VersionDrift.Compare(agent.Version, baseline),
                    AgentOs.FamilyOf(agent.AgentOs, agent.OsDescription), agent.OsDescription)));
            }
        }
        var sorted = agents
            .OrderBy(agent => agent.PoolName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(agent => agent.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new AllAgentsResponse(profile.Id, freshness, sorted);
    }

    public async Task<QueueResponse> QueueAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var freshness = await QueueFreshnessAsync(profile, cancellationToken);
        var pools = new List<PoolQueueSummary>();
        if (freshness[0].AsOf is { } asOf)
        {
            var snapshots = await db.QueueSnapshots.AsNoTracking()
                .Where(queue => queue.ProfileId == profile.Id && queue.CapturedAt == asOf)
                .ToListAsync(cancellationToken);
            pools.AddRange(snapshots
                .OrderBy(queue => queue.PoolName, StringComparer.OrdinalIgnoreCase)
                .Select(queue => new PoolQueueSummary(
                    queue.PoolId, queue.PoolName, queue.Queued, queue.Running, queue.OldestQueuedAt,
                    queue.OldestQueuedAt is { } oldest ? Math.Max(0, (queue.CapturedAt - oldest).TotalSeconds) : null)));
        }
        return new QueueResponse(profile.Id, freshness, pools);
    }

    public async Task<WaitsResponse> WaitsAsync(
        ConnectionProfile profile, WaitSlices.RangeSpec range, int? poolId, CancellationToken cancellationToken)
    {
        var window = WaitSlices.Window(range, time.GetUtcNow());
        var query = db.JobWaits.AsNoTracking()
            .Where(wait => wait.ProfileId == profile.Id && wait.AssignedAt >= window.From && wait.AssignedAt < window.To);
        if (poolId is { } pool)
        {
            query = query.Where(wait => wait.PoolId == pool);
        }
        var waits = (await query.Select(wait => new { wait.AssignedAt, wait.WaitSeconds }).ToListAsync(cancellationToken))
            .Select(wait => (wait.AssignedAt, wait.WaitSeconds))
            .ToList();
        var slices = WaitSlices.Build(range, window, waits);
        var all = waits.Select(wait => wait.WaitSeconds).ToList();
        return new WaitsResponse(
            profile.Id, range.Name, poolId, (int)range.Slice.TotalSeconds, window.From, window.To,
            all.Count,
            all.Count == 0 ? null : WaitSlices.Percentile(all, 50),
            all.Count == 0 ? null : WaitSlices.Percentile(all, 95),
            await QueueFreshnessAsync(profile, cancellationToken),
            slices);
    }

    /// <summary>The latest queue capture and what the collector says about the queue job: one entry, for the server.</summary>
    private async Task<List<CollectionFreshness>> QueueFreshnessAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var asOf = await db.QueueSnapshots.AsNoTracking()
            .Where(queue => queue.ProfileId == profile.Id)
            .OrderByDescending(queue => queue.CapturedAt)
            .Select(queue => (DateTimeOffset?)queue.CapturedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return [new CollectionFreshness(null, asOf, await StateAsync(profile, QueueJob.JobName, cancellationToken))];
    }

    /// <summary>The latest agents capture and what the collector says about the agents job: one entry, for the server.</summary>
    private async Task<(List<CollectionFreshness> Freshness, DateTimeOffset? AsOf)> AgentFreshnessAsync(
        ConnectionProfile profile, CancellationToken cancellationToken)
    {
        var asOf = await LatestCaptureAsync(profile.Id, cancellationToken);
        return ([new CollectionFreshness(null, asOf, await StateAsync(profile, AgentsJob.JobName, cancellationToken))], asOf);
    }

    private async Task<string> StateAsync(ConnectionProfile profile, string job, CancellationToken cancellationToken) =>
        (await collector.GetAsync(cancellationToken))
            .FirstOrDefault(status => status.ProfileId == profile.Id && status.Job == job)?.State ?? "never";

    private async Task<DateTimeOffset?> LatestCaptureAsync(Guid profileId, CancellationToken cancellationToken) =>
        await db.AgentSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.ProfileId == profileId)
            .OrderByDescending(snapshot => snapshot.CapturedAt)
            .Select(snapshot => (DateTimeOffset?)snapshot.CapturedAt)
            .FirstOrDefaultAsync(cancellationToken);

    private IQueryable<AgentSnapshot> Latest(Guid profileId, DateTimeOffset capturedAt) =>
        db.AgentSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.ProfileId == profileId && snapshot.CapturedAt == capturedAt);
}
