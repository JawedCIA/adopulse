using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Builds (F-032), per project: every build in progress with its stages (one capture per run), and
/// each completed build once, for typical durations and failure history. The first run reads the last
/// 7 days of completed builds; later runs read from a little before the newest one stored. The item
/// count is running builds, newly stored completed builds, and failed builds whose details were read.
///
/// Running builds are captured and saved first, so the Pipelines page fills even while history loads.
/// Completed builds are saved page by page and capped per run, so a large backfill (a busy server's 7
/// days) is spread over several runs and a run stopped by its time limit keeps what it stored.
/// </summary>
public sealed class BuildsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "builds";

    /// <summary>The share of the run time limit a run may use before it stops starting new reads.</summary>
    public const double TimeShare = 0.75;

    /// <summary>How far back the first run reads completed builds.</summary>
    public static readonly TimeSpan FirstWindow = TimeSpan.FromDays(7);

    /// <summary>
    /// Later runs start this much before the newest stored finish time, so a build reported a little
    /// late is not missed; builds already stored are skipped.
    /// </summary>
    public static readonly TimeSpan Overlap = TimeSpan.FromMinutes(10);

    /// <summary>Completed builds read per project in one run; the next run continues from the newest stored.</summary>
    public const int MaxCompletedPerRun = 2000;

    private const int PageSize = 200;

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Builds;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "build")?.Status switch
        {
            "notPermitted" => "Builds are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Builds are not available on this server (from the last Test connection).",
            _ => null,
        };
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var projects = new List<string>();
        await foreach (var project in context.Client.GetProjectsAsync(context.Collection, PageSize, cancellationToken))
        {
            if (!string.IsNullOrEmpty(project.Name))
            {
                projects.Add(project.Name);
            }
        }

        // First every project's running builds, saved as one capture.
        var running = 0;
        foreach (var project in projects)
        {
            running += await CaptureRunningAsync(context, project, cancellationToken);
        }
        context.Db.BuildsCaptures.Add(new BuildsCapture
        {
            ProfileId = context.Profile.Id,
            Collection = context.Collection,
            CapturedAt = context.Now,
            Running = running,
        });
        await context.Db.SaveChangesAsync(cancellationToken);

        // From here on the run keeps to its time budget: it stops starting reads, keeps what it saved, and succeeds.
        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        var outOfTime = () => time.GetElapsedTime(started) >= allowed;

        // Where failures already stored failed (F-033), before the history, so a long backfill cannot starve them.
        var limit = options.Value.Jobs.Builds.MaxFailureDetailsPerRun;
        var details = await ReadFailureDetailsAsync(context, limit, outOfTime, cancellationToken);

        // Then the history, saved as it goes.
        var stored = 0;
        foreach (var project in projects)
        {
            if (outOfTime())
            {
                break;
            }
            stored += await StoreCompletedAsync(context, project, outOfTime, cancellationToken);
        }

        // Then the failures this run stored, while the run's reads allow.
        details += await ReadFailureDetailsAsync(context, limit - details, outOfTime, cancellationToken);
        return running + stored + details;
    }

    /// <summary>
    /// For failed builds not read yet, newest first and at most <paramref name="limit"/>: the first failed (or
    /// abandoned) task, the job and stage above it, and its first error (else its job's). A timeline that is gone
    /// or not permitted marks the build "details not available"; other errors fail the run, so the next run tries
    /// again. Each build is saved as it is read.
    /// </summary>
    private static async Task<int> ReadFailureDetailsAsync(CollectorJobContext context, int limit, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        if (limit <= 0 || outOfTime())
        {
            return 0;
        }
        var pending = await context.Db.CompletedBuilds
            .Where(build => build.ProfileId == context.Profile.Id && build.Collection == context.Collection
                && build.Result == FailedResult && build.FailureDetails == null)
            .OrderByDescending(build => build.FinishTime).ThenByDescending(build => build.BuildId)
            .Take(limit)
            .ToListAsync(cancellationToken);
        var read = 0;
        foreach (var build in pending)
        {
            if (outOfTime())
            {
                break;
            }
            read++;
            Timeline timeline;
            try
            {
                timeline = await context.Client.GetTimelineAsync(context.Collection, build.ProjectName, build.BuildId, cancellationToken);
            }
            catch (AdoException error) when (error.Kind is AdoErrorKind.NotFound or AdoErrorKind.Forbidden)
            {
                build.FailureDetails = CompletedBuild.DetailsUnavailable;
                await context.Db.SaveChangesAsync(cancellationToken);
                continue;
            }
            Describe(build, timeline.Records ?? []);
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return read;
    }

    private const string FailedResult = "failed";

    private static void Describe(CompletedBuild build, IReadOnlyList<TimelineRecord> records)
    {
        build.FailureDetails = CompletedBuild.DetailsRead;
        var byId = records.GroupBy(record => record.Id).ToDictionary(group => group.Key, group => group.First());
        var task = records
            .Where(record => record.Type == "Task" && record.Result is "failed" or "abandoned")
            .OrderBy(record => record.StartTime ?? DateTimeOffset.MaxValue).ThenBy(record => record.Order ?? int.MaxValue)
            .FirstOrDefault();
        if (task is null)
        {
            return;
        }
        TimelineRecord? job = null;
        TimelineRecord? stage = null;
        var seen = new HashSet<Guid>();
        for (var parent = task.ParentId; parent is { } id && seen.Add(id) && byId.TryGetValue(id, out var record); parent = record.ParentId)
        {
            job ??= record.Type == "Job" ? record : null;
            stage ??= record.Type == "Stage" ? record : null;
        }
        build.FailedTask = Text(task.Name, 256);
        build.FailedJob = Text(job?.Name, 256);
        build.FailedStage = Text(stage?.Name, 256);
        build.FailureMessage = Text(FirstError(task) ?? (job is null ? null : FirstError(job)), 500);
    }

    private static string? FirstError(TimelineRecord record) =>
        record.Issues?.FirstOrDefault(issue => issue.Type == "error" && !string.IsNullOrEmpty(issue.Message))?.Message;

    private static string? Text(string? value, int length) => string.IsNullOrEmpty(value) ? null : Truncate(value, length);

    private static async Task<int> CaptureRunningAsync(CollectorJobContext context, string project, CancellationToken cancellationToken)
    {
        var count = 0;
        await foreach (var build in context.Client.GetBuildsAsync(context.Collection, project, BuildStatus.InProgress, null, PageSize, cancellationToken))
        {
            context.Db.RunningBuilds.Add(new RunningBuild
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                ProjectName = Truncate(build.Project?.Name ?? project, 256),
                BuildId = build.Id,
                DefinitionId = build.Definition?.Id ?? 0,
                DefinitionName = Truncate(build.Definition?.Name ?? $"Pipeline {build.Definition?.Id}", 256),
                BuildNumber = Truncate(build.BuildNumber ?? build.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), 256),
                StartTime = build.StartTime,
                CapturedAt = context.Now,
                Stages = await StagesAsync(context, project, build.Id, cancellationToken),
            });
            count++;
        }
        return count;
    }

    /// <summary>The build's Stage records in timeline order; none when the timeline is gone (the build finished or was deleted meanwhile).</summary>
    private static async Task<List<RunningStage>> StagesAsync(CollectorJobContext context, string project, int buildId, CancellationToken cancellationToken)
    {
        Timeline timeline;
        try
        {
            timeline = await context.Client.GetTimelineAsync(context.Collection, project, buildId, cancellationToken);
        }
        catch (AdoException error) when (error.Kind == AdoErrorKind.NotFound)
        {
            return [];
        }
        return [.. (timeline.Records ?? [])
            .Where(record => record.Type == "Stage")
            .OrderBy(record => record.Order ?? int.MaxValue)
            .Select(record => new RunningStage
            {
                Name = Truncate(record.Name ?? "Stage", 256),
                Order = record.Order ?? 0,
                State = record.State ?? "pending",
                Result = record.Result,
            })];
    }

    private static async Task<int> StoreCompletedAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var newest = await context.Db.CompletedBuilds
            .Where(build => build.ProfileId == context.Profile.Id && build.Collection == context.Collection && build.ProjectName == project)
            .MaxAsync(build => (DateTimeOffset?)build.FinishTime, cancellationToken);
        var since = newest is { } last ? last - Overlap : context.Now - FirstWindow;

        var count = 0;
        var read = 0;
        var page = new List<Build>();
        await foreach (var build in context.Client.GetBuildsAsync(context.Collection, project, BuildStatus.Completed, since, PageSize, cancellationToken))
        {
            if (build.FinishTime is null || string.IsNullOrEmpty(build.Result))
            {
                continue;
            }
            page.Add(build);
            read++;
            if (page.Count == PageSize)
            {
                count += await SavePageAsync(context, project, page, cancellationToken);
            }
            // Builds come in finish order, so stopping here leaves the rest for the next run.
            if (read >= MaxCompletedPerRun || (page.Count == 0 && outOfTime()))
            {
                break;
            }
        }
        return count + await SavePageAsync(context, project, page, cancellationToken);
    }

    private static async Task<int> SavePageAsync(CollectorJobContext context, string project, List<Build> page, CancellationToken cancellationToken)
    {
        var added = await AddNewAsync(context, project, page, cancellationToken);
        page.Clear();
        await context.Db.SaveChangesAsync(cancellationToken);
        return added;
    }

    /// <summary>Adds the builds not stored yet (by build id within the collection).</summary>
    private static async Task<int> AddNewAsync(CollectorJobContext context, string project, List<Build> builds, CancellationToken cancellationToken)
    {
        if (builds.Count == 0)
        {
            return 0;
        }
        var ids = builds.Select(build => build.Id).ToList();
        var known = (await context.Db.CompletedBuilds
            .Where(build => build.ProfileId == context.Profile.Id && build.Collection == context.Collection && ids.Contains(build.BuildId))
            .Select(build => build.BuildId)
            .ToListAsync(cancellationToken)).ToHashSet();
        // Builds added earlier in this run are tracked, not saved yet.
        known.UnionWith(context.Db.ChangeTracker.Entries<CompletedBuild>()
            .Where(entry => entry.Entity.ProfileId == context.Profile.Id && entry.Entity.Collection == context.Collection)
            .Select(entry => entry.Entity.BuildId));
        var added = 0;
        foreach (var build in builds.DistinctBy(build => build.Id).Where(build => !known.Contains(build.Id)))
        {
            context.Db.CompletedBuilds.Add(new CompletedBuild
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                ProjectName = Truncate(build.Project?.Name ?? project, 256),
                BuildId = build.Id,
                DefinitionId = build.Definition?.Id ?? 0,
                DefinitionName = Truncate(build.Definition?.Name ?? $"Pipeline {build.Definition?.Id}", 256),
                BuildNumber = Truncate(build.BuildNumber ?? build.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), 256),
                QueueTime = build.QueueTime,
                StartTime = build.StartTime,
                FinishTime = build.FinishTime!.Value,
                Result = Truncate(build.Result!, 32),
            });
            added++;
        }
        return added;
    }

    /// <summary>Server text is kept to the column's length rather than failing the whole run.</summary>
    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
