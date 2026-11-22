using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Trends;

/// <summary>DORA metrics and weekly trends (F-060), from collected builds, test runs, and pull requests.</summary>
public sealed class TrendsQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "30d";
    public const int DefaultWeeks = 13;
    public const int MinWeeks = 4;
    public const int MaxWeeks = 13;

    public static readonly IReadOnlyDictionary<string, int> Windows = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["30d"] = 30,
        ["90d"] = 90,
    };

    private const string Succeeded = "succeeded";
    private const string Canceled = "canceled";

    private static bool Failed(CompletedBuild run) => run.Result is "failed" or "partiallySucceeded";

    public async Task<DoraResponse> DoraAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var days = Windows[window];
        var now = time.GetUtcNow();
        var marked = await MarkedAsync(profile, collections, project, cancellationToken);
        var runs = marked.Count == 0 ? [] : await RunsAsync(profile, collections, project, now.AddDays(-2 * days), cancellationToken);
        var deploymentRuns = runs.Where(run => marked.Contains((run.Collection, run.ProjectName.ToUpperInvariant(), run.DefinitionId))).ToList();
        var pullRequests = await PullRequestsAsync(profile, collections, project, now.AddDays(-2 * days), cancellationToken);

        DoraFigures Figures(DateTimeOffset from, DateTimeOffset to)
        {
            var cycle = Median([.. pullRequests.Where(pr => pr.Status == "completed" && pr.ClosedDate >= from && pr.ClosedDate < to)
                .Select(pr => (pr.ClosedDate!.Value - pr.CreatedDate).TotalHours)]);
            if (marked.Count == 0)
            {
                return new DoraFigures(0, 0, null, null, null, 0, cycle);
            }
            var inWindow = deploymentRuns.Where(run => run.FinishTime >= from && run.FinishTime < to && run.Result != Canceled).ToList();
            var deployments = inWindow.Count(run => run.Result == Succeeded);
            var failures = inWindow.Count(Failed);
            var (restores, notRestored) = Restores(deploymentRuns, from, to);
            return new DoraFigures(deployments, inWindow.Count, deployments / (days / 7.0),
                inWindow.Count == 0 ? null : (double)failures / inWindow.Count, Median(restores), notRestored, cycle);
        }

        var pipelines = deploymentRuns.GroupBy(run => (run.Collection, run.DefinitionId))
            .Select(group => group.MaxBy(run => run.FinishTime)!.DefinitionName)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        return new DoraResponse(profile.Id, await FreshnessAsync(profile, collections, cancellationToken), window,
            marked.Count == 0 ? "notSetUp" : "ready", Figures(now.AddDays(-days), now), Figures(now.AddDays(-2 * days), now.AddDays(-days)),
            pipelines, await ProjectsAsync(profile, collections, cancellationToken));
    }

    public async Task<TrendsResponse> TrendsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, int weeks, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var today = now.UtcDateTime.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var first = new DateTimeOffset(monday.AddDays(-7 * (weeks - 1)), TimeSpan.Zero);
        var marked = await MarkedAsync(profile, collections, project, cancellationToken);
        var runs = await RunsAsync(profile, collections, project, first, cancellationToken);
        var pullRequests = await PullRequestsAsync(profile, collections, project, first.AddDays(-90), cancellationToken);
        var tests = await db.TestRunRecords.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id && collections.Contains(run.Collection) && run.CompletedDate >= first)
            .ToListAsync(cancellationToken);
        if (!string.IsNullOrEmpty(project))
        {
            tests = [.. tests.Where(run => string.Equals(run.Project, project, StringComparison.OrdinalIgnoreCase))];
        }

        var series = new List<TrendWeek>(weeks);
        for (var index = 0; index < weeks; index++)
        {
            var start = first.AddDays(7 * index);
            var end = start.AddDays(7);
            var weekRuns = runs.Where(run => run.FinishTime >= start && run.FinishTime < end).ToList();
            var finished = weekRuns.Where(run => run.Result != Canceled).ToList();
            var deployments = finished.Where(run => marked.Contains((run.Collection, run.ProjectName.ToUpperInvariant(), run.DefinitionId))).ToList();
            var weekTests = tests.Where(run => run.CompletedDate >= start && run.CompletedDate < end).ToList();
            var total = weekTests.Sum(run => run.Total);
            var completed = pullRequests.Where(pr => pr.Status == "completed" && pr.ClosedDate >= start && pr.ClosedDate < end).ToList();
            series.Add(new TrendWeek(
                start.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                weekRuns.Count,
                finished.Count == 0 ? null : (double)finished.Count(run => run.Result == Succeeded) / finished.Count,
                Median([.. weekRuns.Where(run => run.StartTime is not null).Select(run => (run.FinishTime - run.StartTime!.Value).TotalMinutes)]),
                deployments.Count(run => run.Result == Succeeded),
                deployments.Count == 0 ? null : (double)deployments.Count(Failed) / deployments.Count,
                total == 0 ? null : (double)weekTests.Sum(run => run.Passed) / total,
                pullRequests.Count(pr => pr.CreatedDate >= start && pr.CreatedDate < end),
                completed.Count,
                Median([.. completed.Select(pr => (pr.ClosedDate!.Value - pr.CreatedDate).TotalHours)])));
        }
        return new TrendsResponse(profile.Id, await FreshnessAsync(profile, collections, cancellationToken), series, marked.Count > 0,
            await ProjectsAsync(profile, collections, cancellationToken));
    }

    /// <summary>
    /// Restores of failures that happened in [from, to): for each failed run, the time to the next successful run of
    /// the same pipeline (a streak of failures counts once, from its first); failures with no success after are not restored.
    /// </summary>
    private static (List<double> Hours, int NotRestored) Restores(List<CompletedBuild> runs, DateTimeOffset from, DateTimeOffset to)
    {
        var hours = new List<double>();
        var notRestored = 0;
        foreach (var pipeline in runs.Where(run => run.Result != Canceled).GroupBy(run => (run.Collection, run.DefinitionId)))
        {
            DateTimeOffset? failingSince = null;
            foreach (var run in pipeline.OrderBy(run => run.FinishTime))
            {
                if (Failed(run))
                {
                    failingSince ??= run.FinishTime;
                }
                else if (run.Result == Succeeded && failingSince is { } since)
                {
                    if (since >= from && since < to)
                    {
                        hours.Add((run.FinishTime - since).TotalHours);
                    }
                    failingSince = null;
                }
            }
            if (failingSince is { } open && open >= from && open < to)
            {
                notRestored++;
            }
        }
        return (hours, notRestored);
    }

    private static double? Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }
        values.Sort();
        var middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    private async Task<HashSet<(string Collection, string Project, int DefinitionId)>> MarkedAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, CancellationToken cancellationToken)
    {
        var marked = await db.DeploymentPipelines.AsNoTracking()
            .Where(pipeline => pipeline.ProfileId == profile.Id && collections.Contains(pipeline.Collection))
            .ToListAsync(cancellationToken);
        return [.. marked
            .Where(pipeline => string.IsNullOrEmpty(project) || string.Equals(pipeline.Project, project, StringComparison.OrdinalIgnoreCase))
            .Select(pipeline => (pipeline.Collection, pipeline.Project.ToUpperInvariant(), pipeline.DefinitionId))];
    }

    private async Task<List<CompletedBuild>> RunsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var runs = await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id && collections.Contains(run.Collection) && run.FinishTime >= since)
            .ToListAsync(cancellationToken);
        return string.IsNullOrEmpty(project) ? runs : [.. runs.Where(run => string.Equals(run.ProjectName, project, StringComparison.OrdinalIgnoreCase))];
    }

    private async Task<List<PullRequestRecord>> PullRequestsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, DateTimeOffset since, CancellationToken cancellationToken)
    {
        var rows = await db.PullRequestRecords.AsNoTracking()
            .Where(pr => pr.ProfileId == profile.Id && collections.Contains(pr.Collection) && (pr.CreatedDate >= since || pr.ClosedDate >= since))
            .ToListAsync(cancellationToken);
        return string.IsNullOrEmpty(project) ? rows : [.. rows.Where(pr => string.Equals(pr.Project, project, StringComparison.OrdinalIgnoreCase))];
    }

    private async Task<List<CollectionFreshness>> FreshnessAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == BuildsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        foreach (var collection in collections)
        {
            var asOf = await db.BuildsCaptures.AsNoTracking()
                .Where(capture => capture.ProfileId == profile.Id && capture.Collection == collection)
                .OrderByDescending(capture => capture.CapturedAt)
                .Select(capture => (DateTimeOffset?)capture.CapturedAt)
                .FirstOrDefaultAsync(cancellationToken);
            freshness.Add(new CollectionFreshness(collection, asOf, statuses.FirstOrDefault(status => status.Collection == collection)?.State ?? "never"));
        }
        return freshness;
    }

    private async Task<List<string>> ProjectsAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken) =>
        (await db.CompletedBuilds.AsNoTracking()
            .Where(run => run.ProfileId == profile.Id && collections.Contains(run.Collection))
            .Select(run => run.ProjectName).Distinct().ToListAsync(cancellationToken))
        .Order(StringComparer.OrdinalIgnoreCase).ToList();
}
