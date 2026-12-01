using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// The platform inventory (F-076): figures over the whole server, from data already collected, each with the
/// definition of the page it links to (runs: finished, canceled left out; pull requests merged: completed and closed
/// in the window; test pass rate: passed over total less not applicable; deployments: canceled and skipped left out;
/// active users: distinct people). The inventory job's figures (projects, pipelines, repositories, test cases) stay
/// not collected until that job runs.
/// </summary>
public sealed class InventoryQueries(AdoPulseDbContext db, TimeProvider time)
{
    /// <summary>The default "active project" threshold: commits in the last 6 months (F-076; Admins change it).</summary>
    public const int DefaultActiveCommitThreshold = 5;

    private const int WindowDays = 30;
    private const string Ready = "ready";
    private const string NotCollected = "notCollected";
    private const string NotPermitted = "notPermitted";
    private const string NotAvailable = "notAvailable";

    private static readonly InventoryFigure _notCollected = new(NotCollected, null, null, null);

    public async Task<InventoryResponse> GetAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var from = now.AddDays(-WindowDays);
        var collections = profile.Collections;
        var id = profile.Id;

        var lastRuns = (await db.CollectorRuns.AsNoTracking()
                .Where(run => run.ProfileId == id && run.Outcome == CollectorRun.Succeeded && run.FinishedAt != null)
                .Select(run => new { run.Collection, run.Job, run.FinishedAt })
                .ToListAsync(cancellationToken))
            .GroupBy(run => (run.Collection, run.Job))
            .ToDictionary(group => group.Key, group => group.Max(run => run.FinishedAt!.Value));

        var answering = 0;
        foreach (var collection in collections)
        {
            var check = await db.PlatformChecks.AsNoTracking()
                .Where(row => row.ProfileId == id && row.Collection == collection)
                .OrderByDescending(row => row.CheckedAt)
                .Select(row => row.Outcome)
                .FirstOrDefaultAsync(cancellationToken);
            answering += check == "success" ? 1 : 0;
        }

        // Rows inside the window, only the columns the counts need.
        var runs = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == id && run.FinishTime >= from && run.Result != "canceled")
            .Select(run => run.Collection).ToListAsync(cancellationToken);
        var merged = await db.PullRequestRecords.AsNoTracking()
            .Where(pr => pr.ProfileId == id && pr.Status == "completed" && pr.ClosedDate >= from)
            .Select(pr => pr.Collection).ToListAsync(cancellationToken);
        var testRuns = await db.TestRunRecords.AsNoTracking()
            .Where(run => run.ProfileId == id && run.CompletedDate >= from)
            .Select(run => new { run.Collection, run.Total, run.Passed, run.NotApplicable }).ToListAsync(cancellationToken);
        var people = await db.UserActivities.AsNoTracking()
            .Where(row => row.ProfileId == id && row.Hour >= from)
            .Select(row => new { row.Collection, row.PersonId }).Distinct().ToListAsync(cancellationToken);
        var deployments = await db.EnvironmentDeployments.AsNoTracking()
            .Where(row => row.ProfileId == id && row.FinishTime >= from && row.Result != "canceled" && row.Result != "skipped")
            .Select(row => row.Collection).ToListAsync(cancellationToken);
        var workItems = await db.WorkItemCounts.AsNoTracking()
            .Where(row => row.ProfileId == id)
            .Select(row => new { row.Collection, row.Project, row.Type, row.Count }).ToListAsync(cancellationToken);

        // The inventory job's results (F-076): ready per collection once its first full pass has completed.
        var threshold = (await db.InventorySettings.AsNoTracking().SingleOrDefaultAsync(row => row.Id == 1, cancellationToken))?.ActiveCommitThreshold
            ?? DefaultActiveCommitThreshold;
        var passes = (await db.InventoryScans.AsNoTracking()
                .Where(scan => scan.ProfileId == id && scan.CompletedAt != null)
                .Select(scan => new { scan.Collection, scan.CompletedAt })
                .ToListAsync(cancellationToken))
            .ToDictionary(scan => scan.Collection, scan => scan.CompletedAt!.Value, StringComparer.OrdinalIgnoreCase);
        var projects = await db.InventoryProjects.AsNoTracking().Where(row => row.ProfileId == id).ToListAsync(cancellationToken);

        var rows = new List<InventoryCollectionRow>();
        var inventories = new Dictionary<string, Inventory>(StringComparer.OrdinalIgnoreCase);
        var perCollection = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
        foreach (var collection in collections)
        {
            var row = new Row(
                Windowed(profile, lastRuns, collection, "builds", "build", runs.Count(name => name == collection),
                    await OldestAsync(db.CompletedBuilds.Where(run => run.ProfileId == id && run.Collection == collection).Select(run => (DateTimeOffset?)run.FinishTime), cancellationToken), from),
                Windowed(profile, lastRuns, collection, "pullRequests", "git", merged.Count(name => name == collection),
                    await OldestAsync(db.PullRequestRecords.Where(pr => pr.ProfileId == id && pr.Collection == collection).Select(pr => (DateTimeOffset?)pr.CreatedDate), cancellationToken), from),
                Windowed(profile, lastRuns, collection, "tests", "test", testRuns.Count(run => run.Collection == collection),
                    await OldestAsync(db.TestRunRecords.Where(run => run.ProfileId == id && run.Collection == collection).Select(run => (DateTimeOffset?)run.CompletedDate), cancellationToken), from),
                PassRate(testRuns.Where(run => run.Collection == collection).Select(run => (run.Total, run.Passed, run.NotApplicable))),
                Windowed(profile, lastRuns, collection, "usage", null, people.Count(row => row.Collection == collection),
                    await OldestAsync(db.UserActivities.Where(row => row.ProfileId == id && row.Collection == collection).Select(row => (DateTimeOffset?)row.Hour), cancellationToken), from),
                Windowed(profile, lastRuns, collection, "environments", "build", deployments.Count(name => name == collection),
                    await OldestAsync(db.EnvironmentDeployments.Where(row => row.ProfileId == id && row.Collection == collection).Select(row => (DateTimeOffset?)row.FinishTime), cancellationToken), from),
                Plain(profile, lastRuns, collection, "workItems", "workItems", workItems.Where(row => row.Collection == collection).Sum(row => (long)row.Count)));
            perCollection[collection] = row;
            var inventory = Inventoried(profile, passes, collection, projects.Where(project => string.Equals(project.Collection, collection, StringComparison.OrdinalIgnoreCase)).ToList(),
                workItems.Where(item => item.Collection == collection).Select(item => (item.Project, item.Type, (long)item.Count)).ToList(), threshold);
            inventories[collection] = inventory;
            var checkAnswered = await db.PlatformChecks.AsNoTracking()
                .Where(check => check.ProfileId == id && check.Collection == collection)
                .OrderByDescending(check => check.CheckedAt).Select(check => check.Outcome).FirstOrDefaultAsync(cancellationToken) == "success";
            rows.Add(new InventoryCollectionRow(collection, checkAnswered, new InventoryCollectionCounts(
                inventory.Projects, inventory.Active, inventory.BuildPipelines, inventory.ReleasePipelines, inventory.Repositories,
                row.WorkItems, inventory.TestCases,
                row.Runs, row.Merged, row.TestRuns, row.PassRate, row.Users, row.Deployments)));
        }

        var (pools, agents, online) = await AgentsAsync(profile, lastRuns, cancellationToken);
        var allRows = perCollection.Values.ToList();
        var totalUsers = Total(allRows.Select(row => row.Users)) is { Status: Ready } users
            ? users with { Value = people.Select(row => row.PersonId).Distinct(StringComparer.Ordinal).LongCount() }
            : Total(allRows.Select(row => row.Users));
        var all = inventories.Values.ToList();
        var totals = new InventoryTotals(
            Total(all.Select(inventory => inventory.Projects)), Total(all.Select(inventory => inventory.Active)),
            pools, agents, online,
            Total(all.Select(inventory => inventory.BuildPipelines)), Total(all.Select(inventory => inventory.ReleasePipelines)),
            Total(all.Select(inventory => inventory.Repositories)),
            Total(allRows.Select(row => row.WorkItems)), Total(all.Select(inventory => inventory.TestCases)),
            Total(allRows.Select(row => row.Runs)),
            Total(allRows.Select(row => row.Merged)),
            Total(allRows.Select(row => row.TestRuns)),
            PassRate(testRuns.Select(run => (run.Total, run.Passed, run.NotApplicable))),
            totalUsers,
            Total(allRows.Select(row => row.Deployments)));

        return new InventoryResponse(profile.Id, collections.Count, answering, threshold, totals, rows);
    }

    private sealed record Inventory(
        InventoryFigure Projects, InventoryFigure Active, InventoryFigure BuildPipelines, InventoryFigure ReleasePipelines,
        InventoryFigure Repositories, InventoryFigure TestCases);

    /// <summary>
    /// One collection's inventory figures from the job's latest full pass. Active: a run, a work item change, or at
    /// least <paramref name="threshold"/> commits in 6 months; commits were counted up to the threshold in force during
    /// the pass, so a project active only through commits is judged against a raised threshold from the next pass.
    /// Counts the job could not read (an area not permitted) are left out of the sums.
    /// </summary>
    private static Inventory Inventoried(
        ConnectionProfile profile, Dictionary<string, DateTimeOffset> passes, string collection, List<InventoryProject> projects,
        List<(string Project, string Type, long Count)> workItems, int threshold)
    {
        if (!passes.TryGetValue(collection, out var asOf))
        {
            return new Inventory(_notCollected, _notCollected, _notCollected, _notCollected, _notCollected, _notCollected);
        }
        InventoryFigure Counted(string area, Func<InventoryProject, int?> count) =>
            AreaStatus(profile, area) is { } status
                ? new(status, null, null, null)
                : new(Ready, asOf, projects.Sum(project => (long)(count(project) ?? 0)), null);
        var active = projects.LongCount(project =>
            project.HadRun || project.HadWorkItemChange || (project.RecentCommits >= threshold && project.CommitsCap >= threshold));
        var testCases = projects.Where(project => project.TestCaseType is not null)
            .Sum(project => workItems.Where(item => string.Equals(item.Project, project.Name, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Type, project.TestCaseType, StringComparison.OrdinalIgnoreCase)).Sum(item => item.Count));
        return new Inventory(
            new(Ready, asOf, projects.Count, null),
            new(Ready, asOf, active, null),
            Counted("build", project => project.BuildPipelines),
            Counted("build", project => project.ReleasePipelines),
            Counted("git", project => project.Repositories),
            AreaStatus(profile, "workItems") is { } workItemStatus ? new(workItemStatus, null, null, null) : new(Ready, asOf, testCases, null));
    }

    private sealed record Row(
        InventoryFigure Runs, InventoryFigure Merged, InventoryFigure TestRuns, double? PassRate, InventoryFigure Users,
        InventoryFigure Deployments, InventoryFigure WorkItems);

    /// <summary>
    /// Pools and agents from each collection's latest agent snapshot. On Azure DevOps Server the pools belong to the
    /// server, so a pool or agent seen through several collections counts once (by its id), with its newest state.
    /// </summary>
    private async Task<(InventoryFigure Pools, InventoryFigure Agents, InventoryFigure Online)> AgentsAsync(
        ConnectionProfile profile, Dictionary<(string Collection, string Job), DateTimeOffset> lastRuns, CancellationToken cancellationToken)
    {
        var status = AreaStatus(profile, "distributedTask");
        if (status is not null)
        {
            return (new(status, null, null, null), new(status, null, null, null), new(status, null, null, null));
        }
        var seen = new Dictionary<(int Pool, int Agent), (DateTimeOffset CapturedAt, string Status)>();
        DateTimeOffset? asOf = null;
        foreach (var collection in profile.Collections)
        {
            if (!lastRuns.TryGetValue((collection, "agents"), out var ran))
            {
                continue;
            }
            asOf = asOf is null || ran < asOf ? ran : asOf;
            var latest = await db.AgentSnapshots.AsNoTracking()
                .Where(row => row.ProfileId == profile.Id && row.Collection == collection)
                .OrderByDescending(row => row.CapturedAt).Select(row => (DateTimeOffset?)row.CapturedAt).FirstOrDefaultAsync(cancellationToken);
            if (latest is null)
            {
                continue;
            }
            foreach (var agent in await db.AgentSnapshots.AsNoTracking()
                .Where(row => row.ProfileId == profile.Id && row.Collection == collection && row.CapturedAt == latest)
                .Select(row => new { row.PoolId, row.AgentId, row.Status }).ToListAsync(cancellationToken))
            {
                if (!seen.TryGetValue((agent.PoolId, agent.AgentId), out var known) || known.CapturedAt < latest.Value)
                {
                    seen[(agent.PoolId, agent.AgentId)] = (latest.Value, agent.Status);
                }
            }
        }
        if (asOf is null)
        {
            return (_notCollected, _notCollected, _notCollected);
        }
        return (
            new(Ready, asOf, seen.Keys.Select(key => key.Pool).Distinct().LongCount(), null),
            new(Ready, asOf, seen.Count, null),
            new(Ready, asOf, seen.Values.LongCount(value => string.Equals(value.Status, "online", StringComparison.OrdinalIgnoreCase)), null));
    }

    private static async Task<DateTimeOffset?> OldestAsync(IQueryable<DateTimeOffset?> times, CancellationToken cancellationToken) =>
        await times.OrderBy(value => value).FirstOrDefaultAsync(cancellationToken);

    private static InventoryFigure Windowed(
        ConnectionProfile profile, Dictionary<(string Collection, string Job), DateTimeOffset> lastRuns, string collection, string job, string? area,
        long value, DateTimeOffset? oldest, DateTimeOffset from)
    {
        var figure = Plain(profile, lastRuns, collection, job, area, value);
        return figure.Status == Ready && oldest is { } start && start > from ? figure with { Since = start } : figure;
    }

    private static InventoryFigure Plain(
        ConnectionProfile profile, Dictionary<(string Collection, string Job), DateTimeOffset> lastRuns, string collection, string job, string? area, long value)
    {
        if (area is not null && AreaStatus(profile, area) is { } status)
        {
            return new(status, null, null, null);
        }
        return lastRuns.TryGetValue((collection, job), out var ran) ? new(Ready, ran, value, null) : _notCollected;
    }

    /// <summary>notPermitted or notAvailable when the last Test connection found the area so; null otherwise.</summary>
    private static string? AreaStatus(ConnectionProfile profile, string area) =>
        profile.ProbeAreas.FirstOrDefault(candidate => candidate.Area == area)?.Status switch
        {
            "notPermitted" => NotPermitted,
            "notAvailable" => NotAvailable,
            _ => null,
        };

    /// <summary>
    /// A server-wide figure: the sum of its ready collections, as of the oldest of them, since the latest start of
    /// their data; not permitted or not available only when every collection is; otherwise not collected.
    /// </summary>
    private static InventoryFigure Total(IEnumerable<InventoryFigure> figures)
    {
        var list = figures.ToList();
        var ready = list.Where(figure => figure.Status == Ready).ToList();
        if (ready.Count > 0)
        {
            return new(Ready, ready.Min(figure => figure.AsOf), ready.Sum(figure => figure.Value ?? 0), ready.Max(figure => figure.Since));
        }
        if (list.Count > 0 && list.All(figure => figure.Status == list[0].Status) && list[0].Status != NotCollected)
        {
            return list[0];
        }
        return _notCollected;
    }

    /// <summary>Passed over total less not applicable, as on the Tests page; null with nothing counted.</summary>
    private static double? PassRate(IEnumerable<(int Total, int Passed, int NotApplicable)> runs)
    {
        var list = runs.ToList();
        var counted = list.Sum(run => run.Total - run.NotApplicable);
        return counted > 0 ? (double)list.Sum(run => run.Passed) / counted : null;
    }
}
