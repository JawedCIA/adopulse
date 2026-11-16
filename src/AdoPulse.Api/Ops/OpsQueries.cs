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
public sealed class OpsQueries(AdoPulseDbContext db, CollectorStatusQuery collector)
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
