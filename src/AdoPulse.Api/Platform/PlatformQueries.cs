using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Platform;

/// <summary>Platform health (F-051) from the platform job's checks and the per-minute request totals.</summary>
public sealed class PlatformQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "24h";

    /// <summary>The window, and the size of one timeline bucket.</summary>
    public static readonly IReadOnlyDictionary<string, (TimeSpan Length, TimeSpan Bucket)> Windows =
        new Dictionary<string, (TimeSpan, TimeSpan)>(StringComparer.Ordinal)
        {
            ["1h"] = (TimeSpan.FromHours(1), TimeSpan.FromMinutes(5)),
            ["24h"] = (TimeSpan.FromHours(24), TimeSpan.FromMinutes(5)),
            ["7d"] = (TimeSpan.FromDays(7), TimeSpan.FromHours(1)),
        };

    /// <summary>The status rules: how recent "recent" is, and the limits.</summary>
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(15);
    public const int FailedInARowForDown = 3;
    public const double MinimumAvailability = 0.99;
    public const int MaximumP95Ms = 2000;
    public const double MaximumErrorRate = 0.05;
    public static readonly TimeSpan StuckAfter = TimeSpan.FromMinutes(30);

    public async Task<PlatformHealthResponse> HealthAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var (length, bucket) = Windows[window];
        var now = time.GetUtcNow();
        var since = now - length;
        var recentSince = now - Recent;

        var checks = await db.PlatformChecks.AsNoTracking()
            .Where(check => check.ProfileId == profile.Id && collections.Contains(check.Collection) && check.CheckedAt >= since)
            .OrderBy(check => check.CheckedAt).ThenBy(check => check.Id)
            .ToListAsync(cancellationToken);
        var minutes = await db.PlatformMinutes.AsNoTracking()
            .Where(minute => minute.ProfileId == profile.Id && minute.Minute >= since)
            .ToListAsync(cancellationToken);
        var pending = await db.PendingProjects.AsNoTracking()
            .Where(project => project.ProfileId == profile.Id && collections.Contains(project.Collection))
            .ToListAsync(cancellationToken);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == PlatformJob.JobName)
            .ToList();
        var lastChecked = await db.PlatformChecks.AsNoTracking()
            .Where(check => check.ProfileId == profile.Id && collections.Contains(check.Collection))
            .GroupBy(check => check.Collection)
            .Select(group => new { Collection = group.Key, At = group.Max(check => check.CheckedAt) })
            .ToListAsync(cancellationToken);
        var freshness = collections.Select(collection => new CollectionFreshness(collection,
            lastChecked.FirstOrDefault(row => row.Collection == collection)?.At,
            statuses.FirstOrDefault(status => status.Collection == collection)?.State ?? "never")).ToList();

        var latest = checks.LastOrDefault();
        var breaker = latest is null ? "unknown" : latest.Outcome == "circuitOpen" ? "open" : "closed";
        var (status, reasons) = Status(checks, minutes.Where(minute => minute.Minute >= recentSince).ToList(), recentSince);

        var timeline = new List<PlatformPoint>();
        var count = (int)(length.Ticks / bucket.Ticks);
        for (var index = count; index >= 1; index--)
        {
            var start = now - (bucket * index);
            var end = start + bucket;
            var inBucket = Totals(minutes.Where(minute => minute.Minute >= start && minute.Minute < end));
            var bucketChecks = checks.Where(check => check.CheckedAt >= start && check.CheckedAt < end).ToList();
            timeline.Add(new PlatformPoint(start, inBucket.Requests, inBucket.Errors, inBucket.P50Ms, inBucket.P95Ms,
                bucketChecks.Count == 0 ? null : (double)bucketChecks.Count(check => check.Succeeded) / bucketChecks.Count));
        }

        var areas = minutes.GroupBy(minute => minute.Area)
            .Select(group => (group.Key, Totals: Totals(group)))
            .OrderByDescending(area => area.Totals.Requests).ThenBy(area => area.Key, StringComparer.Ordinal)
            .Select(area => new PlatformAreaHealth(area.Key, area.Totals.Requests, area.Totals.Errors, area.Totals.ErrorRate, area.Totals.Throttled,
                area.Totals.CircuitOpen, area.Totals.P50Ms, area.Totals.P95Ms, area.Totals.MaxMs))
            .ToList();
        var stuck = pending
            .Where(project => project.LastUpdateTime is { } updated && updated <= now - StuckAfter)
            .OrderBy(project => project.LastUpdateTime)
            .Select(project => new StuckProject(project.Collection, project.Name, project.State, project.LastUpdateTime!.Value))
            .ToList();

        return new PlatformHealthResponse(
            profile.Id, freshness, window, status, reasons,
            checks.Count == 0 ? null : (double)checks.Count(check => check.Succeeded) / checks.Count,
            checks.Count, checks.Count(check => !check.Succeeded),
            await db.PlatformChecks.AsNoTracking()
                .Where(check => check.ProfileId == profile.Id && collections.Contains(check.Collection) && check.Outcome == "success")
                .MaxAsync(check => (DateTimeOffset?)check.CheckedAt, cancellationToken),
            breaker, Totals(minutes), areas, timeline, stuck, profile.ProbedAt,
            [.. profile.ProbeAreas.Select(area => new PlatformProbeArea(area.Area, area.Status))]);
    }

    /// <summary>Down, degraded, up, or unknown, by the rules in the class, with the reasons.</summary>
    private static (string Status, IReadOnlyList<string> Reasons) Status(List<PlatformCheck> checks, List<PlatformMinute> recentMinutes, DateTimeOffset recentSince)
    {
        if (checks.Count == 0)
        {
            return ("unknown", []);
        }
        var down = new List<string>();
        if (checks[^1].Outcome == "circuitOpen")
        {
            down.Add("Calls are paused after repeated failures.");
        }
        if (checks.Count >= FailedInARowForDown && checks.TakeLast(FailedInARowForDown).All(check => !check.Succeeded))
        {
            down.Add($"The last {FailedInARowForDown} checks failed.");
        }
        if (down.Count > 0)
        {
            return ("down", down);
        }

        var degraded = new List<string>();
        var recentChecks = checks.Where(check => check.CheckedAt >= recentSince).ToList();
        if (recentChecks.Count > 0 && (double)recentChecks.Count(check => check.Succeeded) / recentChecks.Count < MinimumAvailability)
        {
            degraded.Add("Availability over the last 15 minutes is under 99%.");
        }
        var recent = Totals(recentMinutes);
        if (recent.P95Ms > MaximumP95Ms)
        {
            degraded.Add("Response time (p95) over the last 15 minutes is over 2 seconds.");
        }
        if (recent.Requests > 0 && recent.ErrorRate > MaximumErrorRate)
        {
            degraded.Add("More than 5% of requests over the last 15 minutes failed.");
        }
        return (degraded.Count > 0 ? "degraded" : "up", degraded);
    }

    private static PlatformTotals Totals(IEnumerable<PlatformMinute> minutes)
    {
        var buckets = new long[PlatformMinute.LatencyBoundsMilliseconds.Count + 1];
        int requests = 0, errors = 0, throttled = 0, circuitOpen = 0;
        long max = 0;
        foreach (var minute in minutes)
        {
            requests += minute.Sent;
            errors += minute.ServerErrors + minute.Timeouts + minute.NetworkErrors;
            throttled += minute.Throttled;
            circuitOpen += minute.CircuitOpen;
            max = Math.Max(max, minute.MaxMilliseconds);
            for (var index = 0; index < buckets.Length && index < minute.Latency.Length; index++)
            {
                buckets[index] += minute.Latency[index];
            }
        }
        var timed = buckets.Sum();
        return new PlatformTotals(requests, errors, requests == 0 ? 0 : (double)errors / requests, throttled, circuitOpen,
            Percentile(buckets, timed, 0.50, max), Percentile(buckets, timed, 0.95, max), timed == 0 ? null : max);
    }

    /// <summary>
    /// The percentile estimated from the buckets: the bucket holding that rank, interpolated linearly within its
    /// bounds, and never above the longest request seen (which also stands in for the open-ended last bucket).
    /// </summary>
    private static int? Percentile(long[] buckets, long total, double share, long max)
    {
        if (total == 0)
        {
            return null;
        }
        var rank = (long)Math.Ceiling(share * total);
        long before = 0;
        for (var index = 0; index < buckets.Length; index++)
        {
            if (before + buckets[index] >= rank && buckets[index] > 0)
            {
                var lower = index == 0 ? 0 : PlatformMinute.LatencyBoundsMilliseconds[index - 1];
                var upper = index < PlatformMinute.LatencyBoundsMilliseconds.Count ? PlatformMinute.LatencyBoundsMilliseconds[index] : max;
                var estimate = lower + ((upper - lower) * (double)(rank - before) / buckets[index]);
                return (int)Math.Round(Math.Min(estimate, max));
            }
            before += buckets[index];
        }
        return (int)max;
    }
}
