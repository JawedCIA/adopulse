using System.Buffers.Text;
using System.Globalization;
using System.Text;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>Reads failed pipeline runs for the Failed runs page (F-033).</summary>
public sealed class FailureQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    public const string DefaultWindow = "24h";
    public const int DefaultTop = 50;
    public const int MaxTop = 200;

    /// <summary>How many pipelines and tasks the "Most failing" lists hold.</summary>
    public const int TopCount = 5;

    private const string Failed = "failed";

    public static readonly IReadOnlyDictionary<string, TimeSpan> Windows = new Dictionary<string, TimeSpan>(StringComparer.Ordinal)
    {
        ["24h"] = TimeSpan.FromHours(24),
        ["7d"] = TimeSpan.FromDays(7),
    };

    /// <summary>A position in the newest-first list: after this finish time, build id, and collection.</summary>
    public sealed record Cursor(DateTimeOffset FinishTime, int BuildId, string Collection)
    {
        public string Encode() => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            $"{FinishTime.UtcTicks.ToString(CultureInfo.InvariantCulture)}|{BuildId.ToString(CultureInfo.InvariantCulture)}|{Collection}"));

        /// <summary>Null when the text is not a cursor this endpoint wrote.</summary>
        public static Cursor? Decode(string text)
        {
            byte[] bytes;
            try
            {
                bytes = Base64Url.DecodeFromChars(text);
            }
            catch (FormatException)
            {
                return null;
            }
            var parts = Encoding.UTF8.GetString(bytes).Split('|', 3);
            return parts.Length == 3
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                && ticks is >= 0 and <= 3_155_378_975_999_999_999
                && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var buildId)
                && parts[2].Length is > 0 and <= 256
                ? new Cursor(new DateTimeOffset(ticks, TimeSpan.Zero), buildId, parts[2])
                : null;
        }
    }

    public async Task<FailedRunsResponse> FailedAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, int? definitionId,
        int top, Cursor? after, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var since = time.GetUtcNow() - Windows[window];
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == BuildsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        var projects = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var pipelines = new Dictionary<(string Project, int DefinitionId), string>();
        var completed = 0;
        var failingPipelines = new List<FailingPipeline>();
        var failingTasks = new Dictionary<string, int>(StringComparer.Ordinal);
        var page = new List<CompletedBuild>();
        foreach (var collection in collections)
        {
            var asOf = await db.BuildsCaptures.AsNoTracking()
                .Where(capture => capture.ProfileId == profile.Id && capture.Collection == collection)
                .OrderByDescending(capture => capture.CapturedAt)
                .Select(capture => (DateTimeOffset?)capture.CapturedAt)
                .FirstOrDefaultAsync(cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));

            // One pass over the window: every pipeline that finished a run, with its completed and failed runs. It
            // gives the filter choices, and the counts for the chosen project and pipeline.
            var inWindow = await db.CompletedBuilds.AsNoTracking()
                .Where(build => build.ProfileId == profile.Id && build.Collection == collection && build.FinishTime >= since)
                .GroupBy(build => new { build.ProjectName, build.DefinitionId })
                .Select(group => new
                {
                    group.Key.ProjectName,
                    group.Key.DefinitionId,
                    Name = group.Max(build => build.DefinitionName),
                    Completed = group.Count(),
                    Failed = group.Count(build => build.Result == Failed),
                })
                .ToListAsync(cancellationToken);
            // Project names compare without regard to case, as Azure DevOps does.
            bool Chosen(string projectName, int definition) =>
                (string.IsNullOrEmpty(project) || string.Equals(projectName, project, StringComparison.OrdinalIgnoreCase))
                && (definitionId is null || definition == definitionId);
            foreach (var item in inWindow)
            {
                projects.Add(item.ProjectName);
                pipelines.TryAdd((item.ProjectName, item.DefinitionId), item.Name ?? $"Pipeline {item.DefinitionId}");
                if (!Chosen(item.ProjectName, item.DefinitionId))
                {
                    continue;
                }
                completed += item.Completed;
                if (item.Failed > 0)
                {
                    failingPipelines.Add(new FailingPipeline(
                        collection, item.ProjectName, item.DefinitionId, item.Name ?? $"Pipeline {item.DefinitionId}", item.Failed, item.Completed));
                }
            }

            var chosen = db.CompletedBuilds.AsNoTracking()
                .Where(build => build.ProfileId == profile.Id && build.Collection == collection && build.FinishTime >= since);
            if (!string.IsNullOrEmpty(project))
            {
                var names = inWindow.Select(item => item.ProjectName).Where(name => string.Equals(name, project, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
                chosen = chosen.Where(build => names.Contains(build.ProjectName));
            }
            if (definitionId is { } definition)
            {
                chosen = chosen.Where(build => build.DefinitionId == definition);
            }

            foreach (var row in await chosen
                .Where(build => build.Result == Failed && build.FailedTask != null)
                .GroupBy(build => build.FailedTask)
                .Select(group => new { Task = group.Key, Count = group.Count() })
                .ToListAsync(cancellationToken))
            {
                failingTasks[row.Task!] = failingTasks.GetValueOrDefault(row.Task!) + row.Count;
            }

            var failedRuns = chosen.Where(build => build.Result == Failed);
            if (after is not null)
            {
                var at = after.FinishTime;
                var id = after.BuildId;
                // Newest first, then by build id downwards, then by collection name.
                var laterCollection = string.CompareOrdinal(collection, after.Collection) > 0;
                failedRuns = failedRuns.Where(build => build.FinishTime < at
                    || (build.FinishTime == at && (build.BuildId < id || (build.BuildId == id && laterCollection))));
            }
            page.AddRange(await failedRuns
                .OrderByDescending(build => build.FinishTime).ThenByDescending(build => build.BuildId)
                .Take(top + 1)
                .ToListAsync(cancellationToken));
        }

        var ordered = page
            .OrderByDescending(build => build.FinishTime).ThenByDescending(build => build.BuildId).ThenBy(build => build.Collection, StringComparer.Ordinal)
            .ToList();
        var runs = ordered.Take(top).Select(build => new FailedRun(
            build.Collection, build.ProjectName, build.DefinitionId, build.DefinitionName, build.BuildId, build.BuildNumber, build.FinishTime,
            build.StartTime is { } start ? Math.Max(0, (build.FinishTime - start).TotalSeconds) : null,
            build.FailureDetails ?? "pending", build.FailedStage, build.FailedJob, build.FailedTask, build.FailureMessage,
            PipelineQueries.RunUrl(profile.BaseUrl, build.Collection, build.ProjectName, build.BuildId))).ToList();
        var next = ordered.Count > top && runs.Count > 0
            ? new Cursor(runs[^1].FinishTime, runs[^1].BuildId, runs[^1].Collection).Encode()
            : null;

        var failed = failingPipelines.Sum(item => item.Failed);
        var topPipelines = failingPipelines
            .OrderByDescending(item => item.Failed).ThenBy(item => item.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.DefinitionId)
            .Take(TopCount)
            .ToList();
        var topTasks = failingTasks
            .Select(item => new FailingTask(item.Key, item.Value))
            .OrderByDescending(item => item.Failed).ThenBy(item => item.Task, StringComparer.OrdinalIgnoreCase)
            .Take(TopCount)
            .ToList();
        var summary = new FailureSummary(failed, completed, completed == 0 ? null : (double)failed / completed, topPipelines, topTasks);

        return new FailedRunsResponse(
            profile.Id, freshness, window, summary, runs, next, [.. projects],
            [.. pipelines
                .Select(item => new PipelineChoice(item.Key.Project, item.Key.DefinitionId, item.Value))
                .OrderBy(item => item.Project, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.PipelineName, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.DefinitionId)]);
    }
}
