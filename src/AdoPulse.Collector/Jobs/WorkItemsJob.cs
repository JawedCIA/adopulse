using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Work item statistics (F-040), for any process and any number of work items. Each run lists the projects
/// (tracking new ones and dropping ones gone from the server), then per project refreshes the work item
/// types' state categories and asks the <see cref="IWorkItemCountSource"/> (by default
/// <see cref="WiqlScanCountSource"/>) to bring the counts up to date. A run stops starting new projects or
/// reads once <see cref="TimeShare"/> of the run time limit has passed, saves its place, and ends
/// successfully, so a long first count shows as "counting", never as a failing collector. The item count is
/// work items read.
/// </summary>
public sealed class WorkItemsJob(IOptions<CollectorOptions> options, TimeProvider time, IEnumerable<IWorkItemCountSource> sources) : ICollectorJob
{
    /// <summary>The share of the run time limit a run may use before it stops starting new reads.</summary>
    public const double TimeShare = 0.75;

    public const string JobName = "workItems";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.WorkItems;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "workItems")?.Status switch
        {
            "notPermitted" => "Work items are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Work items are not available on this server (from the last Test connection).",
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

        await TrackProjectsAsync(context, projects, cancellationToken);
        var source = SourceFor(context.Profile);

        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        var outOfTime = () => time.GetElapsedTime(started) >= allowed;

        var read = 0;
        foreach (var project in projects)
        {
            if (outOfTime())
            {
                // The rest waits for the next run.
                break;
            }
            await RefreshCategoriesAsync(context, project, cancellationToken);
            await SwitchSourceAsync(context, project, source.Name, cancellationToken);
            read += await source.RefreshAsync(context, project, outOfTime, cancellationToken);
        }
        return read;
    }

    /// <summary>
    /// The source for this profile (F-044): the setting when it forces one, else Analytics where the last Test
    /// connection found it available and the WIQL scan otherwise. A later registration of the same name wins,
    /// so a host or test can replace a source.
    /// </summary>
    private IWorkItemCountSource SourceFor(ConnectionProfile profile)
    {
        var setting = options.Value.Jobs.WorkItems.Source;
        var name = setting.ToUpperInvariant() switch
        {
            "ANALYTICS" => AnalyticsCountSource.SourceName,
            "WIQL" => WiqlScanCountSource.SourceName,
            _ => profile.ProbeAreas.Any(area => area.Area == "analytics" && area.Status == "available")
                ? AnalyticsCountSource.SourceName
                : WiqlScanCountSource.SourceName,
        };
        return sources.LastOrDefault(candidate => candidate.Name == name)
            ?? throw new InvalidOperationException($"No work item count source named '{name}' is registered.");
    }

    /// <summary>
    /// When a project's source changes: to Analytics, the scan's per-item rows are dropped (Analytics needs none);
    /// to the scan, a fresh full pass starts, so the project shows as counting until it completes.
    /// </summary>
    private static async Task SwitchSourceAsync(CollectorJobContext context, string project, string name, CancellationToken cancellationToken)
    {
        var scan = await context.Db.WorkItemScans.SingleAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (scan.Source == name)
        {
            return;
        }
        if (name == AnalyticsCountSource.SourceName)
        {
            await context.Db.WorkItemRecords
                .Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && row.Project == project)
                .ExecuteDeleteAsync(cancellationToken);
        }
        else
        {
            scan.PassId = Guid.NewGuid();
            scan.PassStartedAt = context.Now;
            scan.PassPosition = 0;
            scan.PassScanned = 0;
            scan.FirstPassCompleted = false;
            scan.LastPassCompletedAt = null;
            scan.ChangedSince = null;
        }
        scan.Source = name;
        await context.Db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Every project the server lists gets a scan record, so a project a run has not reached yet counts as "not
    /// counted yet", never as finished; a project the server no longer lists is dropped with all its data.
    /// </summary>
    private static async Task TrackProjectsAsync(CollectorJobContext context, List<string> projects, CancellationToken cancellationToken)
    {
        var known = await context.Db.WorkItemScans
            .Where(scan => scan.ProfileId == context.Profile.Id && scan.Collection == context.Collection)
            .Select(scan => scan.Project)
            .ToListAsync(cancellationToken);
        var gone = known.Where(project => !projects.Contains(project, StringComparer.Ordinal)).ToList();
        if (gone.Count > 0)
        {
            await context.Db.WorkItemRecords.Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && gone.Contains(row.Project)).ExecuteDeleteAsync(cancellationToken);
            await context.Db.WorkItemCounts.Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && gone.Contains(row.Project)).ExecuteDeleteAsync(cancellationToken);
            await context.Db.WorkItemStateCategories.Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && gone.Contains(row.Project)).ExecuteDeleteAsync(cancellationToken);
            await context.Db.WorkItemScans.Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && gone.Contains(row.Project)).ExecuteDeleteAsync(cancellationToken);
        }
        foreach (var project in projects.Where(project => !known.Contains(project, StringComparer.Ordinal)))
        {
            context.Db.WorkItemScans.Add(new WorkItemScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                PassId = Guid.NewGuid(),
                PassStartedAt = context.Now,
            });
        }
        await context.Db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Each type's states and their categories, as the server sends them (any process, any names).</summary>
    private static async Task RefreshCategoriesAsync(CollectorJobContext context, string project, CancellationToken cancellationToken)
    {
        var fresh = new List<WorkItemStateCategory>();
        foreach (var type in await context.Client.GetWorkItemTypesAsync(context.Collection, project, cancellationToken))
        {
            if (string.IsNullOrEmpty(type.Name))
            {
                continue;
            }
            foreach (var state in await context.Client.GetWorkItemTypeStatesAsync(context.Collection, project, type.Name, cancellationToken))
            {
                if (string.IsNullOrEmpty(state.Name) || fresh.Any(known => known.Type == type.Name && known.State == state.Name))
                {
                    continue;
                }
                fresh.Add(new WorkItemStateCategory
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    Project = Truncate(project, 256),
                    Type = Truncate(type.Name, 256),
                    State = Truncate(state.Name, 256),
                    Category = Truncate(string.IsNullOrEmpty(state.Category) ? "Unknown" : state.Category, 64),
                });
            }
        }
        await context.Db.WorkItemStateCategories
            .Where(category => category.ProfileId == context.Profile.Id && category.Collection == context.Collection && category.Project == project)
            .ExecuteDeleteAsync(cancellationToken);
        context.Db.WorkItemStateCategories.AddRange(fresh);
        await context.Db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Server text is kept to the column's length rather than failing the whole run.</summary>
    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
