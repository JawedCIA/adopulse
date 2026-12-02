using System.Globalization;
using AdoPulse.Api.Environments;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Platform;
using AdoPulse.Collector;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Alerting;

/// <summary>
/// One subject of a condition: whether the condition holds for it (true), does not (false), and what was measured.
/// A subject that is not listed has no data, and its alert is left as it is.
/// </summary>
public sealed record AlertFinding(string SubjectKey, string Subject, bool Holds, string Summary);

/// <summary>
/// Checks each alert condition (F-061) against data already collected, through the same queries as the pages, so
/// an alert and the page it points to agree.
/// </summary>
public sealed class AlertFindings(
    AdoPulseDbContext db, OpsQueries ops, OverviewQueries overview, PlatformQueries platform, CollectorStatusQuery collector, TimeProvider time)
{
    private const string Connection = "";

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<AlertFinding>>> FindAsync(
        ConnectionProfile profile, IReadOnlyDictionary<string, AlertRule> rules, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(rules);
        var collections = profile.Collections;
        var findings = new Dictionary<string, IReadOnlyList<AlertFinding>>();
        double Threshold(string condition, double fallback) => rules.TryGetValue(condition, out var rule) && rule.Threshold is { } value ? value : fallback;

        // Pools belong to the server (F-081): each pool is one subject, keyed by its id.
        var pools = await ops.PoolsAsync(profile, cancellationToken);
        var queue = await ops.QueueAsync(profile, cancellationToken);
        if (pools.Pools.Count > 0)
        {
            var idle = pools.Pools.Select(pool => new AlertFinding(Key(pool.PoolId), pool.PoolName, pool.Idle == 0,
                    $"{pool.PoolName}: {pool.Idle} of {pool.Total} agents idle"))
                .Concat(queue.Pools
                    .Where(entry => !pools.Pools.Any(pool => pool.PoolId == entry.PoolId))
                    .Select(entry => new AlertFinding(Key(entry.PoolId), entry.PoolName, true, $"{entry.PoolName}: no agents")));
            findings[AlertConditions.IdleAgents] = [.. idle];

            var offline = Threshold(AlertConditions.AgentsOffline, 1);
            findings[AlertConditions.AgentsOffline] = [.. pools.Pools.Select(pool => new AlertFinding(Key(pool.PoolId), pool.PoolName,
                pool.Offline >= offline, $"{pool.PoolName}: {pool.Offline} of {pool.Total} agents offline"))];
        }

        var figures = await overview.GetAsync(profile, collections, cancellationToken);
        if (figures.Queue.P95WaitSeconds is { } p95)
        {
            var minutes = Threshold(AlertConditions.WaitP95, 5);
            var value = string.Create(CultureInfo.InvariantCulture, $"p95 wait {p95 / 60:F1} min");
            findings[AlertConditions.WaitP95] = [new AlertFinding(Connection, "Queue", p95 >= minutes * 60,
                string.Create(CultureInfo.InvariantCulture, $"{value}, over {minutes:0.#} min"))];
        }
        if (figures.Results.Status == "ready")
        {
            var failed = figures.Results.FailedLastHour;
            findings[AlertConditions.FailedRuns] = [new AlertFinding(Connection, "Pipeline runs", failed >= Threshold(AlertConditions.FailedRuns, 1),
                $"{failed} failed run{(failed == 1 ? "" : "s")} in the last hour")];
        }

        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && (status.Collection is null || collections.Contains(status.Collection)) && status.State != "never")
            .ToList();
        findings[AlertConditions.Collector] = [.. statuses
            .GroupBy(status => status.Job)
            .Select(job =>
            {
                var bad = job.FirstOrDefault(status => status.State is "late" or "failing");
                return new AlertFinding(job.Key, job.Key, bad is not null, bad is null ? $"{job.Key} is ok" : $"{job.Key} is {bad.State}");
            })];

        var health = await platform.HealthAsync(profile, collections, "1h", cancellationToken);
        if (health.Status != "unknown")
        {
            var reasons = health.Reasons.Count == 0 ? "" : $": {string.Join(" ", health.Reasons)}";
            findings[AlertConditions.Platform] = [new AlertFinding(Connection, "Azure DevOps", health.Status is "down" or "degraded",
                Cut($"Azure DevOps is {health.Status}{reasons}"))];
        }

        findings[AlertConditions.ProductionDeploymentFailed] = await ProductionAsync(profile, collections, cancellationToken);
        return findings;
    }

    /// <summary>For each Production-tier environment, whether its newest deployment failed.</summary>
    private async Task<IReadOnlyList<AlertFinding>> ProductionAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var tiers = await EnvironmentTiers.Resolver.LoadAsync(db, profile.Id, cancellationToken);
        var since = time.GetUtcNow().AddDays(-7);
        var recent = await db.EnvironmentDeployments.AsNoTracking()
            .Where(deployment => deployment.ProfileId == profile.Id && collections.Contains(deployment.Collection) && deployment.FinishTime >= since
                && deployment.Result != "canceled" && deployment.Result != "skipped")
            .ToListAsync(cancellationToken);
        return [.. recent
            .Where(deployment => tiers.TierOf(deployment.Environment) == EnvironmentTiers.Production)
            .GroupBy(deployment => (deployment.Collection, deployment.Kind, deployment.EnvironmentId))
            .Select(group =>
            {
                var last = group.MaxBy(deployment => deployment.FinishTime)!;
                var failed = last.Result is "failed" or "abandoned";
                return new AlertFinding($"{group.Key.Collection}/{group.Key.Kind}/{group.Key.EnvironmentId}", Cut($"{last.Project} · {last.Environment}"), failed,
                    Cut($"Deployment to {last.Environment} ({last.Project}) {last.Result}"));
            })];
    }

    /// <summary>A pool's subject key: its id alone, since pools belong to the server (F-081; before, "collection/poolId").</summary>
    private static string Key(int poolId) => poolId.ToString(CultureInfo.InvariantCulture);

    private static string Cut(string text) => text.Length <= 250 ? text : text[..250];
}
