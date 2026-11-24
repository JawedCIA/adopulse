using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// One minute of the Overview timeline (F-070). Queued, busy, idle, offline, and running are each collection's last
/// capture in the minute, added up across collections; null when no collection captured anything that minute.
/// Succeeded and failed are runs that finished in the minute (failed or partiallySucceeded; canceled left out), null
/// only when the builds job captured nothing in the whole window. The p95 wait is of jobs assigned in the minute.
/// </summary>
public sealed record TimelinePoint(
    DateTimeOffset Minute, int? Queued, int? Busy, int? Idle, int? Offline, int? Running, int? Succeeded, int? Failed, double? P95WaitSeconds);

/// <summary>GET /api/ops/overview/timeline: the points oldest first, ending with the current minute, and the newest capture.</summary>
public sealed record TimelineResponse(Guid ConnectionId, int Minutes, DateTimeOffset? AsOf, IReadOnlyList<TimelinePoint> Points);

/// <summary>The Overview timeline (F-070), from the snapshots the Agents, Queue, and Pipelines pages already read.</summary>
public sealed class TimelineQueries(AdoPulseDbContext db, TimeProvider time)
{
    public const int DefaultMinutes = 60;
    public const int MinMinutes = 15;
    public const int MaxMinutes = 180;

    public async Task<TimelineResponse> GetAsync(ConnectionProfile profile, IReadOnlyList<string> collections, int minutes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var current = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);
        var from = current.AddMinutes(-(minutes - 1));
        static DateTimeOffset MinuteOf(DateTimeOffset at) => new(at.Year, at.Month, at.Day, at.Hour, at.Minute, 0, TimeSpan.Zero);

        var agents = await db.AgentSnapshots.AsNoTracking()
            .Where(agent => agent.ProfileId == profile.Id && collections.Contains(agent.Collection) && agent.CapturedAt >= from)
            .Select(agent => new { agent.Collection, agent.CapturedAt, agent.Status, agent.Enabled, agent.Busy })
            .ToListAsync(cancellationToken);
        var queues = await db.QueueSnapshots.AsNoTracking()
            .Where(queue => queue.ProfileId == profile.Id && collections.Contains(queue.Collection) && queue.CapturedAt >= from)
            .Select(queue => new { queue.Collection, queue.CapturedAt, queue.Queued })
            .ToListAsync(cancellationToken);
        var captures = await db.BuildsCaptures.AsNoTracking()
            .Where(capture => capture.ProfileId == profile.Id && collections.Contains(capture.Collection) && capture.CapturedAt >= from)
            .Select(capture => new { capture.Collection, capture.CapturedAt, capture.Running })
            .ToListAsync(cancellationToken);
        var runs = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id && collections.Contains(run.Collection) && run.FinishTime >= from && run.Result != "canceled")
            .Select(run => new { run.FinishTime, run.Result })
            .ToListAsync(cancellationToken);
        var waits = await db.JobWaits.AsNoTracking()
            .Where(wait => wait.ProfileId == profile.Id && collections.Contains(wait.Collection) && wait.AssignedAt >= from)
            .Select(wait => new { wait.AssignedAt, wait.WaitSeconds })
            .ToListAsync(cancellationToken);

        // Each collection's last capture in each minute.
        var lastAgents = agents.GroupBy(agent => (agent.Collection, Minute: MinuteOf(agent.CapturedAt)))
            .Select(group =>
            {
                var at = group.Max(agent => agent.CapturedAt);
                return (group.Key.Minute, Agents: group.Where(agent => agent.CapturedAt == at).ToList());
            })
            .ToLookup(entry => entry.Minute, entry => entry.Agents);
        var lastQueues = queues.GroupBy(queue => (queue.Collection, Minute: MinuteOf(queue.CapturedAt)))
            .Select(group =>
            {
                var at = group.Max(queue => queue.CapturedAt);
                return (group.Key.Minute, Queued: group.Where(queue => queue.CapturedAt == at).Sum(queue => queue.Queued));
            })
            .ToLookup(entry => entry.Minute, entry => entry.Queued);
        var lastCaptures = captures.GroupBy(capture => (capture.Collection, Minute: MinuteOf(capture.CapturedAt)))
            .Select(group => (group.Key.Minute, group.MaxBy(capture => capture.CapturedAt)!.Running))
            .ToLookup(entry => entry.Minute, entry => entry.Running);
        var finished = runs.ToLookup(run => MinuteOf(run.FinishTime));
        var assigned = waits.ToLookup(wait => MinuteOf(wait.AssignedAt), wait => wait.WaitSeconds);
        var buildsSeen = captures.Count > 0;

        var points = new List<TimelinePoint>(minutes);
        for (var minute = from; minute <= current; minute = minute.AddMinutes(1))
        {
            var minuteAgents = lastAgents[minute].SelectMany(list => list).ToList();
            var hasAgents = lastAgents[minute].Any();
            var minuteQueues = lastQueues[minute].ToList();
            var minuteRunning = lastCaptures[minute].ToList();
            var minuteRuns = finished[minute].ToList();
            var minuteWaits = assigned[minute].ToList();
            points.Add(new TimelinePoint(
                minute,
                minuteQueues.Count == 0 ? null : minuteQueues.Sum(),
                hasAgents ? minuteAgents.Count(agent => agent.Busy) : null,
                hasAgents ? minuteAgents.Count(agent => agent.Status == "online" && agent.Enabled && !agent.Busy) : null,
                hasAgents ? minuteAgents.Count(agent => agent.Status != "online") : null,
                minuteRunning.Count == 0 ? null : minuteRunning.Sum(),
                buildsSeen ? minuteRuns.Count(run => run.Result == "succeeded") : null,
                buildsSeen ? minuteRuns.Count(run => run.Result is "failed" or "partiallySucceeded") : null,
                minuteWaits.Count == 0 ? null : WaitSlices.Percentile(minuteWaits, 95)));
        }

        var times = agents.Select(agent => agent.CapturedAt).Concat(queues.Select(queue => queue.CapturedAt)).Concat(captures.Select(capture => capture.CapturedAt)).ToList();
        return new TimelineResponse(profile.Id, minutes, times.Count == 0 ? null : times.Max(), points);
    }
}
