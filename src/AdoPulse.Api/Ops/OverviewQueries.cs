using System.Globalization;
using AdoPulse.Api.Environments;
using AdoPulse.Api.Platform;
using AdoPulse.Api.Trends;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// The Overview (F-037), from data already collected, through the same queries as the pages it links to, so its
/// figures agree with theirs. Health checks use documented defaults: every pool has an idle online agent; p95 wait in
/// the last hour under <see cref="MaxP95WaitSeconds"/>; no failed runs in the last hour; every collector job ok.
/// </summary>
public sealed class OverviewQueries(
    AdoPulseDbContext db, OpsQueries ops, PlatformQueries platform, TrendsQueries trends, CollectorStatusQuery collector, TimeProvider time)
{
    public const double MaxP95WaitSeconds = 300;

    private const string Ready = "ready";
    private const string NotCollected = "notCollected";
    private const string NotAvailable = "notAvailable";
    private const string Ok = "ok";
    private const string Warning = "warning";
    private const string Unknown = "unknown";

    private static readonly string[] _flowJobs = [AgentsJob.JobName, QueueJob.JobName, BuildsJob.JobName];
    private static readonly string[] _stateOrder = ["ok", "never", "skipped", "late", "failing"];

    private static bool Failed(CompletedBuild run) => run.Result is "failed" or "partiallySucceeded";

    public async Task<OverviewResponse> GetAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && (status.Collection is null || collections.Contains(status.Collection)))
            .ToList();
        bool Skipped(string job) => statuses.Any(status => status.Job == job) && statuses.Where(status => status.Job == job).All(status => status.State == "skipped");
        string StageStatus(string job, DateTimeOffset? asOf) => asOf is not null ? Ready : Skipped(job) ? NotAvailable : NotCollected;

        // Agents and the pools the queue job saw (every pool, including those without agents). Pools belong to the
        // server (F-081), so they are the same whichever collections the page shows.
        var pools = await ops.PoolsAsync(profile, cancellationToken);
        var agentsAsOf = Oldest(pools.Freshness);
        var agents = new OverviewAgents(StageStatus(AgentsJob.JobName, agentsAsOf), agentsAsOf,
            pools.Pools.Sum(pool => pool.Online), pools.Pools.Sum(pool => pool.Busy), pools.Pools.Sum(pool => pool.Idle), pools.Pools.Sum(pool => pool.Offline));

        var queue = await ops.QueueAsync(profile, cancellationToken);
        WaitSlices.TryGetRange("1h", out var hour);
        var waits = await ops.WaitsAsync(profile, hour, null, cancellationToken);
        var queueAsOf = Oldest(queue.Freshness);
        var queueStage = new OverviewQueueStage(StageStatus(QueueJob.JobName, queueAsOf), queueAsOf, queue.Pools.Sum(pool => pool.Queued), waits.P95Seconds);

        // Running pipelines and results come from the builds job.
        var captures = new List<BuildsCapture>();
        foreach (var collection in collections)
        {
            var latest = await db.BuildsCaptures.AsNoTracking()
                .Where(capture => capture.ProfileId == profile.Id && capture.Collection == collection)
                .OrderByDescending(capture => capture.CapturedAt)
                .FirstOrDefaultAsync(cancellationToken);
            if (latest is not null)
            {
                captures.Add(latest);
            }
        }
        DateTimeOffset? buildsAsOf = captures.Count == 0 ? null : captures.Min(capture => capture.CapturedAt);
        var buildsStatus = StageStatus(BuildsJob.JobName, buildsAsOf);
        var running = new OverviewRunning(buildsStatus, buildsAsOf, captures.Sum(capture => capture.Running));
        var runs = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id && collections.Contains(run.Collection) && run.FinishTime >= now.AddHours(-24) && run.Result != "canceled")
            .Select(run => new CompletedBuild
            {
                Collection = run.Collection,
                ProjectName = run.ProjectName,
                DefinitionName = run.DefinitionName,
                BuildNumber = run.BuildNumber,
                FinishTime = run.FinishTime,
                Result = run.Result,
            })
            .ToListAsync(cancellationToken);
        var lastHour = runs.Where(run => run.FinishTime >= now.AddHours(-1)).ToList();
        var results = new OverviewResults(buildsStatus, buildsAsOf, lastHour.Count(run => run.Result == "succeeded"), lastHour.Count(Failed),
            runs.Count, runs.Count(Failed), runs.Count == 0 ? null : (double)runs.Count(run => !Failed(run)) / runs.Count);

        var checks = new List<OverviewCheck>
        {
            IdleCheck(pools, queue),
            WaitCheck(waits.P95Seconds, queueAsOf),
            FailedCheck(buildsAsOf, lastHour.Count(Failed)),
            CollectorCheck(statuses),
        };

        var health = await platform.HealthAsync(profile, collections, "1h", cancellationToken);
        var freshness = collections.Select(collection =>
        {
            var times = new[] { pools.Freshness, queue.Freshness }
                .Select(list => list.FirstOrDefault(entry => entry.Collection == collection || entry.Collection is null)?.AsOf)
                .Append(captures.FirstOrDefault(capture => capture.Collection == collection)?.CapturedAt)
                .ToList();
            var state = statuses.Where(status => (status.Collection == collection || status.Collection is null) && _flowJobs.Contains(status.Job))
                .Select(status => status.State).DefaultIfEmpty("never")
                .MaxBy(state => Array.IndexOf(_stateOrder, state))!;
            return new CollectionFreshness(collection, times.Any(value => value is null) ? times.Where(value => value is not null).Min() : times.Min(), state);
        }).ToList();

        return new OverviewResponse(profile.Id, freshness, queueStage, agents, running, results, checks,
            new OverviewPlatform(health.Status, health.LastContact),
            await ProductionAsync(profile, collections, now, cancellationToken),
            await ChangeFailureRateAsync(profile, collections, cancellationToken),
            await OpenPullRequestsAsync(profile, collections, cancellationToken));
    }

    private static DateTimeOffset? Oldest(IReadOnlyList<CollectionFreshness> freshness) =>
        freshness.Where(entry => entry.AsOf is not null).Select(entry => entry.AsOf).Min();

    private static OverviewCheck IdleCheck(PoolsResponse pools, QueueResponse queue)
    {
        const string label = "Every pool has an idle online agent";
        if (pools.Pools.Count == 0)
        {
            return new OverviewCheck("idleAgents", label, Unknown, "No agents collected yet", null);
        }
        var problems = pools.Pools.Where(pool => pool.Idle == 0)
            .Select(pool => $"{pool.PoolName}: 0 of {pool.Total} agents idle")
            .Concat(queue.Pools
                .Where(entry => !pools.Pools.Any(pool => pool.PoolId == entry.PoolId))
                .Select(entry => $"{entry.PoolName}: no agents"))
            .ToList();
        var total = pools.Pools.Count + queue.Pools.Count(entry => !pools.Pools.Any(pool => pool.PoolId == entry.PoolId));
        var withIdle = pools.Pools.Count(pool => pool.Idle > 0);
        var value = $"{withIdle} of {total} pool{(total == 1 ? "" : "s")} {(withIdle == 1 ? "has" : "have")} an idle agent";
        return problems.Count == 0
            ? new OverviewCheck("idleAgents", label, Ok, value, null)
            : new OverviewCheck("idleAgents", label, Warning, value, string.Join("; ", problems));
    }

    private static OverviewCheck WaitCheck(double? p95, DateTimeOffset? queueAsOf)
    {
        const string label = "p95 wait in the last hour under 5 minutes";
        if (p95 is not { } seconds)
        {
            return new OverviewCheck("waitP95", label, Unknown, queueAsOf is null ? "No queue data yet" : "No jobs started in the last hour", null);
        }
        var value = string.Create(CultureInfo.InvariantCulture, $"p95 wait {seconds / 60:F1} min");
        return seconds < MaxP95WaitSeconds
            ? new OverviewCheck("waitP95", label, Ok, value, null)
            : new OverviewCheck("waitP95", label, Warning, value, $"{value}, over 5 min");
    }

    private static OverviewCheck FailedCheck(DateTimeOffset? buildsAsOf, int failed)
    {
        const string label = "No failed runs in the last hour";
        if (buildsAsOf is null)
        {
            return new OverviewCheck("failedRuns", label, Unknown, "No pipeline runs collected yet", null);
        }
        var value = $"{failed} failed run{(failed == 1 ? "" : "s")} in the last hour";
        return failed == 0 ? new OverviewCheck("failedRuns", label, Ok, value, null) : new OverviewCheck("failedRuns", label, Warning, value, value);
    }

    private static OverviewCheck CollectorCheck(List<CollectorJobStatus> statuses)
    {
        const string label = "Every collector job ok";
        var jobs = statuses.GroupBy(status => status.Job).ToList();
        if (jobs.Count == 0)
        {
            return new OverviewCheck("collector", label, Unknown, "No collector jobs yet", null);
        }
        // A job counts by its worst collection; skipped jobs do not apply to this account and count as fine.
        var worst = jobs.Select(job => (job.Key, State: job.Select(status => status.State).MaxBy(state => Array.IndexOf(_stateOrder, state))!)).ToList();
        var fine = worst.Count(job => job.State is "ok" or "skipped");
        var value = $"{fine} of {worst.Count} collector jobs ok";
        var bad = worst.Where(job => job.State is "late" or "failing").Select(job => $"{job.Key} is {job.State}").ToList();
        if (bad.Count > 0)
        {
            return new OverviewCheck("collector", label, Warning, value, string.Join("; ", bad));
        }
        return worst.Any(job => job.State == "never")
            ? new OverviewCheck("collector", label, Unknown, value, null)
            : new OverviewCheck("collector", label, Ok, value, null);
    }

    private async Task<OverviewCount> ProductionAsync(ConnectionProfile profile, IReadOnlyList<string> collections, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var since = now.AddDays(-7);
        var tiers = await EnvironmentTiers.Resolver.LoadAsync(db, profile.Id, cancellationToken);
        var names = await db.EnvironmentDeployments.AsNoTracking()
            .Where(deployment => deployment.ProfileId == profile.Id && collections.Contains(deployment.Collection) && deployment.FinishTime >= since
                && deployment.Result != "canceled" && deployment.Result != "skipped")
            .Select(deployment => deployment.Environment)
            .ToListAsync(cancellationToken);
        var yamlRead = await db.EnvironmentScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .MaxAsync(scan => scan.ReadAt, cancellationToken);
        var releaseRead = await db.ReleaseScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .MaxAsync(scan => scan.ReadAt, cancellationToken);
        var asOf = yamlRead is null ? releaseRead : releaseRead is null || yamlRead > releaseRead ? yamlRead : releaseRead;
        return asOf is null ? new OverviewCount(null, null) : new OverviewCount(names.Count(name => tiers.TierOf(name) == EnvironmentTiers.Production), asOf);
    }

    private async Task<OverviewRate> ChangeFailureRateAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var dora = await trends.DoraAsync(profile, collections, "30d", null, cancellationToken);
        return new OverviewRate(dora.Status == "ready", dora.Status == "ready" ? dora.Current.ChangeFailureRate : null, Oldest(dora.Freshness));
    }

    private async Task<OverviewCount> OpenPullRequestsAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var asOf = await db.PullRequestScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .MaxAsync(scan => scan.ReadAt, cancellationToken);
        if (asOf is null)
        {
            return new OverviewCount(null, null);
        }
        var open = await db.PullRequestRecords.AsNoTracking()
            .CountAsync(pr => pr.ProfileId == profile.Id && collections.Contains(pr.Collection) && pr.Status == "active", cancellationToken);
        return new OverviewCount(open, asOf);
    }
}
