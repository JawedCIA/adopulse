using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// The tasks each pipeline uses (F-085), per collection. A pipeline is known from its stored completed runs (the builds
/// job's); its latest succeeded or partially succeeded run is read once with Timeline - Get (else, when it has none, its
/// latest failed run: a run that failed or was canceled early may not have expanded the jobs of later stages, so its
/// timeline can lack tasks), and the task reference of each Task record is kept, one row per task and version. A pipeline is read again only
/// when it has a newer run and its last read is at least MinHoursBetweenReads old; pipelines never read come first, then
/// the longest since read, at most MaxTimelinesPerRun per run. Its rows are replaced in one save, so they always come
/// from one run. A timeline that is gone or not permitted counts as read and keeps the earlier rows; other errors fail
/// the run, so the next run tries again. The item count is timelines read.
/// </summary>
public sealed class TaskUsageJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "taskUsage";

    /// <summary>The share of the run time limit a run may use before it stops starting new reads.</summary>
    public const double TimeShare = 0.75;

    private const string FailedResult = "failed";
    private static readonly string[] _successfulResults = ["succeeded", "partiallySucceeded"];
    private const string TaskType = "Task";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.TaskUsage;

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
        var settings = options.Value.Jobs.TaskUsage;
        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);

        var successful = await LatestAsync(context, _successfulResults, cancellationToken);
        var failed = await LatestAsync(context, [FailedResult], cancellationToken);
        var latest = successful.Values
            .Concat(failed.Where(item => !successful.ContainsKey(item.Key)).Select(item => item.Value))
            .ToList();
        var reads = await context.Db.TaskUsageReads
            .Where(read => read.ProfileId == context.Profile.Id && read.Collection == context.Collection)
            .ToDictionaryAsync(read => (read.Project, read.DefinitionId), cancellationToken);

        var dueBefore = context.Now.AddHours(-settings.MinHoursBetweenReads);
        var due = latest
            .Select(build => (Build: build, Read: reads.GetValueOrDefault((build.ProjectName, build.DefinitionId))))
            .Where(item => item.Read is null || (Newer(item.Build, item.Read) && item.Read.ReadAt <= dueBefore))
            .OrderBy(item => item.Read is null ? 0 : 1)
            .ThenBy(item => item.Read?.ReadAt ?? DateTimeOffset.MinValue)
            .ThenBy(item => item.Build.ProjectName, StringComparer.Ordinal)
            .ThenBy(item => item.Build.DefinitionId)
            .Take(settings.MaxTimelinesPerRun)
            .ToList();

        var count = 0;
        foreach (var (build, read) in due)
        {
            if (time.GetElapsedTime(started) >= allowed)
            {
                break;
            }
            count++;
            Timeline? timeline;
            try
            {
                timeline = await context.Client.GetTimelineAsync(context.Collection, build.ProjectName, build.BuildId, cancellationToken);
            }
            catch (AdoException error) when (error.Kind is AdoErrorKind.NotFound or AdoErrorKind.Forbidden)
            {
                timeline = null;
            }
            if (timeline is not null)
            {
                await ReplaceRowsAsync(context, build, timeline.Records ?? [], cancellationToken);
            }
            MarkRead(context, build, read);
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return count;
    }

    /// <summary>Each pipeline's latest stored run with one of the results, by project and definition id.</summary>
    private static async Task<Dictionary<(string Project, int DefinitionId), CompletedBuild>> LatestAsync(
        CollectorJobContext context, string[] results, CancellationToken cancellationToken)
    {
        var profileId = context.Profile.Id;
        var builds = await context.Db.CompletedBuilds.AsNoTracking()
            .Where(build => build.ProfileId == profileId && build.Collection == context.Collection && results.Contains(build.Result))
            .GroupBy(build => new { build.ProjectName, build.DefinitionId })
            .Select(group => group.OrderByDescending(build => build.FinishTime).ThenByDescending(build => build.BuildId).First())
            .ToListAsync(cancellationToken);
        return builds.ToDictionary(build => (build.ProjectName, build.DefinitionId));
    }

    private static bool Newer(CompletedBuild build, TaskUsageRead read) =>
        build.FinishTime > read.FinishTime || (build.FinishTime == read.FinishTime && build.BuildId > read.BuildId);

    /// <summary>Removes the pipeline's rows and adds this run's, one per task and version; saved with the read mark.</summary>
    private static async Task ReplaceRowsAsync(CollectorJobContext context, CompletedBuild build, IReadOnlyList<TimelineRecord> records, CancellationToken cancellationToken)
    {
        var old = await context.Db.TaskUsages
            .Where(usage => usage.ProfileId == context.Profile.Id && usage.Collection == context.Collection
                && usage.Project == build.ProjectName && usage.DefinitionId == build.DefinitionId)
            .ToListAsync(cancellationToken);
        context.Db.TaskUsages.RemoveRange(old);

        var tasks = records
            .Where(record => record.Type == TaskType && record.Task is { } task && task.Id != Guid.Empty
                && !string.IsNullOrWhiteSpace(task.Name) && !string.IsNullOrWhiteSpace(task.Version))
            .Select(record => record.Task!)
            .GroupBy(task => (task.Id, Version: Truncate(task.Version!, 64)))
            .Select(group => group.First());
        foreach (var task in tasks)
        {
            context.Db.TaskUsages.Add(new TaskUsage
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = build.ProjectName,
                DefinitionId = build.DefinitionId,
                DefinitionName = build.DefinitionName,
                TaskId = task.Id,
                TaskName = Truncate(task.Name!, 256),
                TaskVersion = Truncate(task.Version!, 64),
                BuildId = build.BuildId,
                BuildNumber = build.BuildNumber,
                FinishTime = build.FinishTime,
            });
        }
    }

    private static void MarkRead(CollectorJobContext context, CompletedBuild build, TaskUsageRead? read)
    {
        if (read is null)
        {
            read = new TaskUsageRead
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = build.ProjectName,
                DefinitionId = build.DefinitionId,
            };
            context.Db.TaskUsageReads.Add(read);
        }
        read.BuildId = build.BuildId;
        read.FinishTime = build.FinishTime;
        read.ReadAt = context.Now;
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
