using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// Reads the Ops board's data. "Latest" means the most recent capture time for a profile and
/// collection: the agents job writes every agent of a run with the same time, so that capture is one
/// consistent picture.
/// </summary>
public sealed class OpsQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public async Task<PoolsResponse> PoolsAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == AgentsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        var pools = new List<PoolSummary>();
        foreach (var collection in collections)
        {
            var asOf = await LatestCaptureAsync(profile.Id, collection, cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));
            if (asOf is null)
            {
                continue;
            }

            var agents = await Latest(profile.Id, collection, asOf.Value).ToListAsync(cancellationToken);
            pools.AddRange(agents
                .GroupBy(agent => (agent.PoolId, agent.PoolName))
                .Select(pool =>
                {
                    var baseline = VersionDrift.Baseline(pool.Select(agent => agent.Version));
                    return new PoolSummary(
                        collection,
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
                .OrderBy(pool => pool.PoolName, StringComparer.OrdinalIgnoreCase));
        }
        return new PoolsResponse(profile.Id, freshness, pools);
    }

    public async Task<AgentsResponse> AgentsAsync(ConnectionProfile profile, string collection, int poolId, CancellationToken cancellationToken)
    {
        var asOf = await LatestCaptureAsync(profile.Id, collection, cancellationToken);
        var snapshots = asOf is null
            ? []
            : await Latest(profile.Id, collection, asOf.Value).Where(agent => agent.PoolId == poolId).ToListAsync(cancellationToken);
        var baseline = VersionDrift.Baseline(snapshots.Select(agent => agent.Version));
        var agents = snapshots
            .OrderBy(agent => agent.AgentName, StringComparer.OrdinalIgnoreCase)
            .Select(agent => new AgentSummary(
                agent.AgentId, agent.AgentName, agent.Status, agent.Enabled, agent.Busy, agent.Version, agent.CapturedAt,
                agent.CurrentJobName, agent.CurrentRunName, agent.CurrentJobStartedAt,
                agent.LastJobResult, agent.LastJobFinishedAt, agent.StatusChangedAt,
                VersionDrift.Compare(agent.Version, baseline)))
            .ToList();
        return new AgentsResponse(profile.Id, collection, poolId, asOf, baseline, agents);
    }

    public async Task<AllAgentsResponse> AllAgentsAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == AgentsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        var agents = new List<PooledAgentSummary>();
        foreach (var collection in collections)
        {
            var asOf = await LatestCaptureAsync(profile.Id, collection, cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));
            if (asOf is null)
            {
                continue;
            }

            var snapshots = await Latest(profile.Id, collection, asOf.Value).ToListAsync(cancellationToken);
            foreach (var pool in snapshots.GroupBy(agent => agent.PoolId))
            {
                var baseline = VersionDrift.Baseline(pool.Select(agent => agent.Version));
                agents.AddRange(pool.Select(agent => new PooledAgentSummary(
                    collection, agent.PoolId, agent.PoolName,
                    agent.AgentId, agent.AgentName, agent.Status, agent.Enabled, agent.Busy, agent.Version, agent.CapturedAt,
                    agent.CurrentJobName, agent.CurrentRunName, agent.CurrentJobStartedAt,
                    agent.LastJobResult, agent.LastJobFinishedAt, agent.StatusChangedAt,
                    VersionDrift.Compare(agent.Version, baseline))));
            }
        }
        var sorted = agents
            .OrderBy(agent => agent.PoolName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(agent => agent.Collection, StringComparer.OrdinalIgnoreCase)
            .ThenBy(agent => agent.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new AllAgentsResponse(profile.Id, freshness, sorted);
    }

    public async Task<QueueResponse> QueueAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var freshness = await QueueFreshnessAsync(profile, collections, cancellationToken);
        var pools = new List<PoolQueueSummary>();
        foreach (var entry in freshness.Where(entry => entry.AsOf is not null))
        {
            var snapshots = await db.QueueSnapshots.AsNoTracking()
                .Where(queue => queue.ProfileId == profile.Id && queue.Collection == entry.Collection && queue.CapturedAt == entry.AsOf)
                .ToListAsync(cancellationToken);
            pools.AddRange(snapshots
                .OrderBy(queue => queue.PoolName, StringComparer.OrdinalIgnoreCase)
                .Select(queue => new PoolQueueSummary(
                    entry.Collection, queue.PoolId, queue.PoolName, queue.Queued, queue.Running, queue.OldestQueuedAt,
                    queue.OldestQueuedAt is { } oldest ? Math.Max(0, (queue.CapturedAt - oldest).TotalSeconds) : null)));
        }
        return new QueueResponse(profile.Id, freshness, pools);
    }

    public async Task<WaitsResponse> WaitsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, WaitSlices.RangeSpec range, int? poolId, CancellationToken cancellationToken)
    {
        var window = WaitSlices.Window(range, time.GetUtcNow());
        var query = db.JobWaits.AsNoTracking()
            .Where(wait => wait.ProfileId == profile.Id && collections.Contains(wait.Collection)
                && wait.AssignedAt >= window.From && wait.AssignedAt < window.To);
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
            await QueueFreshnessAsync(profile, collections, cancellationToken),
            slices);
    }

    /// <summary>Per collection: the latest queue capture and what the collector says about the queue job.</summary>
    private async Task<List<CollectionFreshness>> QueueFreshnessAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == QueueJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        foreach (var collection in collections)
        {
            var asOf = await db.QueueSnapshots.AsNoTracking()
                .Where(queue => queue.ProfileId == profile.Id && queue.Collection == collection)
                .OrderByDescending(queue => queue.CapturedAt)
                .Select(queue => (DateTimeOffset?)queue.CapturedAt)
                .FirstOrDefaultAsync(cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));
        }
        return freshness;
    }

    private async Task<DateTimeOffset?> LatestCaptureAsync(Guid profileId, string collection, CancellationToken cancellationToken) =>
        await db.AgentSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.ProfileId == profileId && snapshot.Collection == collection)
            .OrderByDescending(snapshot => snapshot.CapturedAt)
            .Select(snapshot => (DateTimeOffset?)snapshot.CapturedAt)
            .FirstOrDefaultAsync(cancellationToken);

    private IQueryable<AgentSnapshot> Latest(Guid profileId, string collection, DateTimeOffset capturedAt) =>
        db.AgentSnapshots.AsNoTracking()
            .Where(snapshot => snapshot.ProfileId == profileId && snapshot.Collection == collection && snapshot.CapturedAt == capturedAt);
}
