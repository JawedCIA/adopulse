using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Test runs and flaky tests (F-042), per project. Automated test runs are read with Runs - Query from where the
/// last run stopped (the first run looks back <see cref="FirstWindow"/>) in steps of at most 7 days, the query's
/// limit; each completed run is stored once, its pipeline named from the stored build where known. Where the
/// last Test connection found Analytics available, the flaky tests of the last 7 and 30 days are refreshed at
/// most every <see cref="FlakyRefreshEvery"/>, each from one aggregated query, as a snapshot. A run stops
/// starting new reads at <see cref="TimeShare"/> of the run time limit and succeeds. The item count is runs
/// stored plus flaky tests found.
/// </summary>
public sealed class TestsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "tests";

    public const double TimeShare = 0.75;

    /// <summary>How far back the first run reads test runs.</summary>
    public static readonly TimeSpan FirstWindow = TimeSpan.FromDays(30);

    /// <summary>Later runs start this much before where the last one ended, so a run updated late is not missed.</summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan FlakyRefreshEvery = TimeSpan.FromHours(1);

    /// <summary>The windows the flaky tests are kept for.</summary>
    public static readonly IReadOnlyList<int> FlakyWindows = [7, 30];

    private const string CompletedState = "Completed";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Tests;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "test")?.Status switch
        {
            "notPermitted" => "Test runs are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Test runs are not available on this server (from the last Test connection).",
            _ => null,
        };
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var projects = new List<string>();
        await foreach (var project in context.Client.GetProjectsAsync(context.Collection, 200, cancellationToken))
        {
            if (!string.IsNullOrEmpty(project.Name))
            {
                projects.Add(project.Name);
            }
        }

        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        var outOfTime = () => time.GetElapsedTime(started) >= allowed;
        var analytics = context.Profile.ProbeAreas.Any(area => area.Area == "analytics" && area.Status == "available");

        var items = 0;
        foreach (var project in projects)
        {
            if (outOfTime())
            {
                break;
            }
            var scan = await ScanAsync(context, project, cancellationToken);
            items += await ReadRunsAsync(context, project, scan, outOfTime, cancellationToken);
            if (analytics && !outOfTime() && (scan.FlakyRefreshedAt is not { } refreshed || context.Now - refreshed >= FlakyRefreshEvery))
            {
                items += await RefreshFlakyAsync(context, project, scan, cancellationToken);
            }
        }
        return items;
    }

    private static async Task<TestsScan> ScanAsync(CollectorJobContext context, string project, CancellationToken cancellationToken)
    {
        var scan = await context.Db.TestsScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (scan is null)
        {
            scan = new TestsScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                UpdatedSince = context.Now - FirstWindow,
            };
            context.Db.TestsScans.Add(scan);
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return scan;
    }

    /// <summary>Runs updated from the scan's position to now, a window of at most 7 days at a time, each saved when read.</summary>
    private static async Task<int> ReadRunsAsync(
        CollectorJobContext context, string project, TestsScan scan, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var stored = 0;
        while (scan.UpdatedSince < context.Now && !outOfTime())
        {
            var from = scan.UpdatedSince;
            var to = from + AzureDevOps.AdoClient.MaxTestRunWindow < context.Now ? from + AzureDevOps.AdoClient.MaxTestRunWindow : context.Now;
            var runs = new List<TestRun>();
            await foreach (var run in context.Client.QueryTestRunsAsync(context.Collection, project, from, to, cancellationToken))
            {
                runs.Add(run);
            }
            stored += await StoreAsync(context, project, runs, cancellationToken);
            // The window is read: the next one starts a little before its end, unless this one reached now.
            scan.UpdatedSince = to >= context.Now ? context.Now - Overlap : to;
            if (to >= context.Now)
            {
                scan.ReadThroughAt = context.Now;
            }
            await context.Db.SaveChangesAsync(cancellationToken);
            if (to >= context.Now)
            {
                break;
            }
        }
        return stored;
    }

    private static async Task<int> StoreAsync(CollectorJobContext context, string project, List<TestRun> runs, CancellationToken cancellationToken)
    {
        var completed = runs.Where(run => run.State == CompletedState && run.CompletedDate is not null).DistinctBy(run => run.Id).ToList();
        if (completed.Count == 0)
        {
            return 0;
        }
        var ids = completed.Select(run => run.Id).ToList();
        var known = (await context.Db.TestRunRecords
            .Where(record => record.ProfileId == context.Profile.Id && record.Collection == context.Collection && ids.Contains(record.RunId))
            .Select(record => record.RunId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var fresh = completed.Where(run => !known.Contains(run.Id)).ToList();
        var buildIds = fresh.Select(run => int.TryParse(run.Build?.Id, out var id) ? id : 0).Where(id => id > 0).ToList();
        var builds = await context.Db.CompletedBuilds
            .Where(build => build.ProfileId == context.Profile.Id && build.Collection == context.Collection && buildIds.Contains(build.BuildId))
            .Select(build => new { build.BuildId, build.DefinitionId, build.DefinitionName })
            .ToDictionaryAsync(build => build.BuildId, cancellationToken);
        foreach (var run in fresh)
        {
            var buildId = int.TryParse(run.Build?.Id, out var parsed) ? parsed : 0;
            var definitionId = builds.TryGetValue(buildId, out var build) ? build.DefinitionId : run.PipelineReference?.PipelineId ?? 0;
            context.Db.TestRunRecords.Add(new TestRunRecord
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                RunId = run.Id,
                Project = Truncate(project, 256),
                DefinitionId = definitionId,
                PipelineName = Truncate(build?.DefinitionName ?? $"Pipeline {definitionId}", 256),
                BuildId = buildId,
                State = CompletedState,
                Total = Math.Max(0, run.TotalTests),
                Passed = Math.Max(0, run.PassedTests),
                Failed = Math.Max(0, run.UnanalyzedTests),
                NotApplicable = Math.Max(0, run.NotApplicableTests),
                Incomplete = Math.Max(0, run.IncompleteTests),
                CompletedDate = run.CompletedDate!.Value,
                DurationSeconds = run.StartedDate is { } start ? Math.Max(0, (run.CompletedDate!.Value - start).TotalSeconds) : null,
            });
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return fresh.Count;
    }

    /// <summary>Replaces the project's flaky tests of each window with what Analytics reports now.</summary>
    private static async Task<int> RefreshFlakyAsync(CollectorJobContext context, string project, TestsScan scan, CancellationToken cancellationToken)
    {
        var found = 0;
        foreach (var days in FlakyWindows)
        {
            var rows = await context.Client.GetFlakyTestsAsync(context.Collection, project, context.Now.AddDays(-days), cancellationToken);
            await context.Db.FlakyTests
                .Where(flaky => flaky.ProfileId == context.Profile.Id && flaky.Collection == context.Collection && flaky.Project == project && flaky.WindowDays == days)
                .ExecuteDeleteAsync(cancellationToken);
            var kept = rows
                .Where(row => row.ResultPassCount > 0 && row.ResultFailCount > 0 && !string.IsNullOrEmpty(row.Test?.TestName))
                .Select(row => new FlakyTest
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    Project = Truncate(project, 256),
                    WindowDays = days,
                    PipelineName = Truncate(row.Pipeline?.PipelineName ?? "", 256),
                    TestName = Truncate(row.Test!.TestName!, 512),
                    ContainerName = Truncate(row.Test.ContainerName ?? "", 512),
                    Passed = row.ResultPassCount,
                    Failed = row.ResultFailCount,
                    FlakyMarked = Math.Max(0, row.ResultFlakyCount),
                    ComputedAt = context.Now,
                })
                .ToList();
            context.Db.FlakyTests.AddRange(kept);
            found += kept.Count;
        }
        scan.FlakyRefreshedAt = context.Now;
        await context.Db.SaveChangesAsync(cancellationToken);
        return found;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
