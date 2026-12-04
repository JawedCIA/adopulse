using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>One slice of the agents timeline (F-084): the average number of agents in each state over the slice's snapshots, one decimal; null when the slice has no snapshot.</summary>
public sealed record AgentTimelineSlice(DateTimeOffset Start, double? Busy, double? Idle, double? Offline, double? Disabled);

/// <summary>GET /api/ops/agents/timeline: the slices oldest first, for one pool or all; asOf is the newest snapshot in the window.</summary>
public sealed record AgentTimelineResponse(
    Guid ConnectionId, string Range, int? PoolId, int SliceSeconds, DateTimeOffset From, DateTimeOffset To, DateTimeOffset? AsOf, IReadOnlyList<AgentTimelineSlice> Slices);

/// <summary>One agent's load over the range (F-084): jobs it took, and its busy share (busy snapshots over online, enabled snapshots; null without one).</summary>
public sealed record AgentLoad(int PoolId, string PoolName, int AgentId, string AgentName, int Jobs, double? BusyShare);

/// <summary>GET /api/ops/agents/load: agents most jobs first; jobs is every job assigned in the range, notRecorded those stored before F-084 without an agent.</summary>
public sealed record AgentLoadResponse(
    Guid ConnectionId, string Range, int? PoolId, DateTimeOffset From, DateTimeOffset To, int Jobs, int NotRecorded, IReadOnlyList<AgentLoad> Agents);

/// <summary>
/// The Agents page's history (F-084), from the agent snapshots and job waits already stored. Each agent has one state, as
/// on the capacity donut: disabled, then offline, then busy, otherwise idle. The 1-hour range reads the snapshots
/// themselves (5-minute slices); 24 hours and 7 days read the hourly summary the agents job keeps (<see cref="AgentHour"/>),
/// one row per agent per hour instead of one per agent every 30 seconds. Counting happens in the database either way.
/// </summary>
public sealed class AgentHistoryQueries(AdoPulseDbContext db, TimeProvider time)
{
    /// <summary>The ranges the Agents page offers; their slices are the queue waits' (F-031).</summary>
    public static IReadOnlyList<string> RangeNames { get; } = ["1h", "24h", "7d"];

    public static bool TryGetRange(string? name, out WaitSlices.RangeSpec range)
    {
        range = null!;
        return RangeNames.Contains(name ?? WaitSlices.DefaultRange) && WaitSlices.TryGetRange(name ?? WaitSlices.DefaultRange, out range);
    }

    /// <summary>Whole hours per slice: read the hourly summary rather than every snapshot.</summary>
    private static bool ByHour(WaitSlices.RangeSpec range) => range.Slice.Ticks % TimeSpan.TicksPerHour == 0;

    /// <summary>Agents per state summed over some captures, and how many captures that was.</summary>
    private sealed record Counts(DateTimeOffset At, int Captures, int Busy, int Idle, int Offline, int Disabled);

    public async Task<AgentTimelineResponse> TimelineAsync(ConnectionProfile profile, WaitSlices.RangeSpec range, int? poolId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(range);
        var window = WaitSlices.Window(range, time.GetUtcNow());

        List<Counts> counts;
        if (ByHour(range))
        {
            // An hour's captures are those of its fullest agent: an agent there for the whole hour was in every capture.
            counts = (await Hours(profile, window, poolId)
                .GroupBy(hour => hour.Hour)
                .Select(group => new
                {
                    At = group.Key,
                    Captures = group.Max(hour => hour.Captures),
                    Busy = group.Sum(hour => hour.Busy),
                    Idle = group.Sum(hour => hour.Idle),
                    Offline = group.Sum(hour => hour.Offline),
                    Disabled = group.Sum(hour => hour.Disabled),
                })
                .ToListAsync(cancellationToken))
                .Select(row => new Counts(row.At, row.Captures, row.Busy, row.Idle, row.Offline, row.Disabled))
                .ToList();
        }
        else
        {
            counts = (await Snapshots(profile, window, poolId)
                .GroupBy(agent => agent.CapturedAt)
                .Select(group => new
                {
                    At = group.Key,
                    Disabled = group.Count(agent => !agent.Enabled),
                    Offline = group.Count(agent => agent.Enabled && agent.Status != "online"),
                    Busy = group.Count(agent => agent.Enabled && agent.Status == "online" && agent.Busy),
                    Idle = group.Count(agent => agent.Enabled && agent.Status == "online" && !agent.Busy),
                })
                .ToListAsync(cancellationToken))
                .Select(row => new Counts(row.At, 1, row.Busy, row.Idle, row.Offline, row.Disabled))
                .ToList();
        }

        var bySlice = counts.ToLookup(count => (int)((count.At - window.From).Ticks / range.Slice.Ticks));
        var slices = new List<AgentTimelineSlice>(range.Count);
        for (var i = 0; i < range.Count; i++)
        {
            var inSlice = bySlice[i].ToList();
            var captures = inSlice.Sum(count => count.Captures);
            double Average(Func<Counts, int> pick) => Math.Round((double)inSlice.Sum(pick) / captures, 1);
            slices.Add(captures == 0
                ? new AgentTimelineSlice(window.From + (range.Slice * i), null, null, null, null)
                : new AgentTimelineSlice(
                    window.From + (range.Slice * i),
                    Average(count => count.Busy),
                    Average(count => count.Idle),
                    Average(count => count.Offline),
                    Average(count => count.Disabled)));
        }
        // The newest snapshot, which an index answers without reading the window.
        var asOf = counts.Count == 0
            ? null
            : await Snapshots(profile, window, poolId).MaxAsync(agent => (DateTimeOffset?)agent.CapturedAt, cancellationToken);
        return new AgentTimelineResponse(profile.Id, range.Name, poolId, (int)range.Slice.TotalSeconds, window.From, window.To, asOf, slices);
    }

    public async Task<AgentLoadResponse> LoadAsync(ConnectionProfile profile, WaitSlices.RangeSpec range, int? poolId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(range);
        var window = WaitSlices.Window(range, time.GetUtcNow());

        var shares = ByHour(range)
            ? await Hours(profile, window, poolId)
                .GroupBy(hour => new { hour.PoolId, hour.AgentId })
                .Select(group => new AgentShare(
                    group.Key.PoolId,
                    group.Key.AgentId,
                    group.Max(hour => hour.AgentName)!,
                    group.Max(hour => hour.PoolName)!,
                    group.Sum(hour => hour.Busy + hour.Idle),
                    group.Sum(hour => hour.Busy)))
                .ToListAsync(cancellationToken)
            : await Snapshots(profile, window, poolId)
                .GroupBy(agent => new { agent.PoolId, agent.AgentId })
                .Select(group => new AgentShare(
                    group.Key.PoolId,
                    group.Key.AgentId,
                    group.Max(agent => agent.AgentName)!,
                    group.Max(agent => agent.PoolName)!,
                    group.Count(agent => agent.Enabled && agent.Status == "online"),
                    group.Count(agent => agent.Enabled && agent.Status == "online" && agent.Busy)))
                .ToListAsync(cancellationToken);

        var jobs = db.JobWaits.AsNoTracking()
            .Where(wait => wait.ProfileId == profile.Id && wait.AssignedAt >= window.From && wait.AssignedAt < window.To);
        if (poolId is { } pool)
        {
            jobs = jobs.Where(wait => wait.PoolId == pool);
        }
        var perAgent = await jobs
            .GroupBy(wait => new { wait.PoolId, wait.AgentId })
            .Select(group => new { group.Key.PoolId, group.Key.AgentId, AgentName = group.Max(wait => wait.AgentName), Jobs = group.Count() })
            .ToListAsync(cancellationToken);

        var poolNames = shares.GroupBy(share => share.PoolId).ToDictionary(group => group.Key, group => group.First().PoolName);
        var jobsByAgent = perAgent.Where(row => row.AgentId is not null).ToDictionary(row => (row.PoolId, AgentId: row.AgentId!.Value));
        var agents = shares
            .Select(share => new AgentLoad(
                share.PoolId,
                share.PoolName,
                share.AgentId,
                share.AgentName,
                jobsByAgent.TryGetValue((share.PoolId, share.AgentId), out var taken) ? taken.Jobs : 0,
                share.Online == 0 ? null : Math.Round((double)share.Busy / share.Online, 3)))
            .Concat(jobsByAgent.Values
                .Where(row => !shares.Any(share => share.PoolId == row.PoolId && share.AgentId == row.AgentId))
                .Select(row => new AgentLoad(
                    row.PoolId,
                    poolNames.GetValueOrDefault(row.PoolId) ?? $"Pool {row.PoolId}",
                    row.AgentId!.Value,
                    row.AgentName ?? $"Agent {row.AgentId}",
                    row.Jobs,
                    null)))
            .OrderByDescending(agent => agent.Jobs)
            .ThenBy(agent => agent.AgentName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(agent => agent.AgentId)
            .ToList();

        return new AgentLoadResponse(
            profile.Id,
            range.Name,
            poolId,
            window.From,
            window.To,
            perAgent.Sum(row => row.Jobs),
            perAgent.Where(row => row.AgentId is null).Sum(row => row.Jobs),
            agents);
    }

    /// <summary>One agent's online (busy or idle) and busy snapshots over the range.</summary>
    private sealed record AgentShare(int PoolId, int AgentId, string AgentName, string PoolName, int Online, int Busy);

    private IQueryable<AgentHour> Hours(ConnectionProfile profile, WaitSlices.SliceWindow window, int? poolId)
    {
        var hours = db.AgentHours.AsNoTracking()
            .Where(hour => hour.ProfileId == profile.Id && hour.Hour >= window.From && hour.Hour < window.To);
        return poolId is { } pool ? hours.Where(hour => hour.PoolId == pool) : hours;
    }

    private IQueryable<AgentSnapshot> Snapshots(ConnectionProfile profile, WaitSlices.SliceWindow window, int? poolId)
    {
        var snapshots = db.AgentSnapshots.AsNoTracking()
            .Where(agent => agent.ProfileId == profile.Id && agent.CapturedAt >= window.From && agent.CapturedAt < window.To);
        return poolId is { } pool ? snapshots.Where(agent => agent.PoolId == pool) : snapshots;
    }
}
