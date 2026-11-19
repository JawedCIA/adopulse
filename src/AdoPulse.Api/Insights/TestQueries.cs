using System.Globalization;
using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Insights;

/// <summary>Reads test pass rates and flaky tests (F-042) for the Tests page.</summary>
public sealed class TestQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "7d";

    /// <summary>The most flaky tests one response lists; <see cref="FlakyTests.Count"/> says how many there are.</summary>
    public const int MaxFlakyListed = 100;

    public static readonly IReadOnlyDictionary<string, int> Windows = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["7d"] = 7,
        ["30d"] = 30,
    };

    public async Task<TestsResponse> TestsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, int? definitionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var days = Windows[window];
        var today = time.GetUtcNow().UtcDateTime.Date;
        var firstDay = today.AddDays(-(days - 1));
        var since = time.GetUtcNow().AddDays(-days);
        var analytics = profile.ProbeAreas.Any(area => area.Area == "analytics" && area.Status == "available");
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == TestsJob.JobName)
            .ToList();

        var freshness = new List<CollectionFreshness>();
        var projects = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var choices = new Dictionary<(string Project, int DefinitionId), string>();
        var runs = new List<TestRunRecord>();
        var flaky = new List<FlakyTest>();
        foreach (var collection in collections)
        {
            var scans = await db.TestsScans.AsNoTracking()
                .Where(scan => scan.ProfileId == profile.Id && scan.Collection == collection)
                .ToListAsync(cancellationToken);
            var asOf = scans.Max(scan => scan.ReadThroughAt);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));
            projects.UnionWith(scans.Select(scan => scan.Project));

            var inWindow = await db.TestRunRecords.AsNoTracking()
                .Where(run => run.ProfileId == profile.Id && run.Collection == collection && run.CompletedDate >= since)
                .ToListAsync(cancellationToken);
            foreach (var run in inWindow.OrderBy(run => run.CompletedDate))
            {
                projects.Add(run.Project);
                choices[(run.Project, run.DefinitionId)] = run.PipelineName;
            }
            // Project names compare without regard to case, as Azure DevOps does.
            var chosen = inWindow.Where(run =>
                (string.IsNullOrEmpty(project) || string.Equals(run.Project, project, StringComparison.OrdinalIgnoreCase))
                && (definitionId is null || run.DefinitionId == definitionId)).ToList();
            runs.AddRange(chosen);

            if (analytics)
            {
                // Analytics names pipelines, so a chosen pipeline is matched by the names its runs carried.
                var pipelineNames = definitionId is null
                    ? null
                    : inWindow.Where(run => run.DefinitionId == definitionId).Select(run => run.PipelineName).ToHashSet(StringComparer.Ordinal);
                flaky.AddRange((await db.FlakyTests.AsNoTracking()
                        .Where(item => item.ProfileId == profile.Id && item.Collection == collection && item.WindowDays == days)
                        .ToListAsync(cancellationToken))
                    .Where(item => (string.IsNullOrEmpty(project) || string.Equals(item.Project, project, StringComparison.OrdinalIgnoreCase))
                        && (pipelineNames is null || pipelineNames.Contains(item.PipelineName))));
            }
        }

        var summary = Summarize(runs);
        var pipelines = runs
            .GroupBy(run => (run.Collection, run.Project, run.DefinitionId))
            .Select(group =>
            {
                var total = Summarize(group);
                return new PipelineTests(group.Key.Collection, group.Key.Project, group.Key.DefinitionId,
                    group.OrderBy(run => run.CompletedDate).Last().PipelineName, total.Runs, total.Total, total.Passed, total.Failed, total.PassRate);
            })
            .OrderBy(item => item.PassRate ?? 2).ThenBy(item => item.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.DefinitionId)
            .ToList();
        var byDay = runs.ToLookup(run => run.CompletedDate.UtcDateTime.Date);
        var trend = Enumerable.Range(0, days)
            .Select(offset => firstDay.AddDays(offset))
            .Select(day =>
            {
                var total = Summarize(byDay[day]);
                return new TestTrendPoint(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), total.Runs, total.PassRate);
            })
            .ToList();
        var flakyItems = flaky
            .Select(item => new FlakyTestItem(item.Collection, item.Project, item.PipelineName, item.TestName, item.ContainerName,
                item.Passed, item.Failed, item.Passed + item.Failed == 0 ? 0 : (double)item.Failed / (item.Passed + item.Failed), item.FlakyMarked))
            .OrderByDescending(item => item.Failed).ThenByDescending(item => item.Flakiness).ThenBy(item => item.TestName, StringComparer.Ordinal)
            .ToList();

        return new TestsResponse(
            profile.Id, freshness, window, summary, pipelines, trend,
            new FlakyTests(analytics, flakyItems.Count, [.. flakyItems.Take(MaxFlakyListed)]),
            [.. projects],
            [.. choices.Select(item => new TestPipelineChoice(item.Key.Project, item.Key.DefinitionId, item.Value))
                .OrderBy(item => item.Project, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.DefinitionId)]);
    }

    private static TestSummary Summarize(IEnumerable<TestRunRecord> runs)
    {
        var list = runs.ToList();
        var total = list.Sum(run => run.Total);
        var passed = list.Sum(run => run.Passed);
        var notApplicable = list.Sum(run => run.NotApplicable);
        var counted = total - notApplicable;
        return new TestSummary(list.Count, total, passed, list.Sum(run => run.Failed), notApplicable, counted > 0 ? (double)passed / counted : null);
    }
}
