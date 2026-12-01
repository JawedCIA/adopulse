using System.Globalization;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// The platform inventory (F-076), per collection. It ticks every 15 minutes; at most once every
/// <see cref="InventoryJobSettings.FullPassHours"/> it starts a full pass over the collection's projects, in name
/// order, and reads per project: its build and YAML pipeline definitions (Definitions - List), classic release
/// pipelines (Release Definitions - List), Git repositories, its Test Case type (by reference name), and the facts behind
/// "active": whether a pipeline run finished, or a work item changed, in the last 6 months (one result each at most),
/// and only when neither did, its commits since then across its repositories, up to the threshold N (Commits - Get
/// Commits with searchCriteria.$top), counting only commits dated after the cutoff. It stores the facts, not the
/// verdict. A run stops starting projects at <see cref="TimeShare"/> of the run time limit and resumes next run; only a
/// finished pass drops projects it no longer saw. An area the account may not read, or one project's failed read, is
/// skipped (its count left unknown), never failing the run. The item count is the projects read.
/// </summary>
public sealed class InventoryJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "inventory";

    public const double TimeShare = 0.75;

    /// <summary>How far back "active" looks.</summary>
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromDays(182);

    /// <summary>The reference name of the Test Case work item type, whatever its display name.</summary>
    public const string TestCaseReferenceName = "Microsoft.VSTS.WorkItemTypes.TestCase";

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Inventory;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.Count == 0 ? "Not tested yet: run Test connection on this connection first." : null;
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var db = context.Db;
        var scan = await db.InventoryScans.SingleOrDefaultAsync(
            row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection, cancellationToken);
        if (scan is null)
        {
            scan = new InventoryScan { ProfileId = context.Profile.Id, Collection = context.Collection };
            db.InventoryScans.Add(scan);
        }
        if (scan.PassStartedAt is null)
        {
            if (scan.CompletedAt is { } done && context.Now - done < TimeSpan.FromHours(options.Value.Jobs.Inventory.FullPassHours))
            {
                return 0;
            }
            scan.PassStartedAt = context.Now;
            scan.LastProject = null;
            await db.SaveChangesAsync(cancellationToken);
        }

        var threshold = (await db.InventorySettings.AsNoTracking().SingleOrDefaultAsync(row => row.Id == 1, cancellationToken))?.ActiveCommitThreshold
            ?? new InventorySetting().ActiveCommitThreshold;
        var cutoff = context.Now - ActiveWindow;

        var projects = new List<(string Id, string Name)>();
        await foreach (var project in context.Client.GetProjectsAsync(context.Collection, 200, cancellationToken))
        {
            if (!string.IsNullOrEmpty(project.Name))
            {
                projects.Add((project.Id.ToString("D"), project.Name));
            }
        }
        projects.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));

        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        var read = 0;
        foreach (var (id, name) in projects)
        {
            if (scan.LastProject is not null && StringComparer.OrdinalIgnoreCase.Compare(name, scan.LastProject) <= 0)
            {
                continue;
            }
            if (time.GetElapsedTime(started) >= allowed)
            {
                // Out of time: the pass resumes after scan.LastProject next run.
                return read;
            }
            var facts = await ReadProjectAsync(context, name, threshold, cutoff, cancellationToken);
            var row = await db.InventoryProjects.SingleOrDefaultAsync(
                candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.ProjectId == id,
                cancellationToken);
            if (row is null)
            {
                row = new InventoryProject { ProfileId = context.Profile.Id, Collection = context.Collection, ProjectId = id, Name = name };
                db.InventoryProjects.Add(row);
            }
            row.Name = Truncate(name, 256);
            row.BuildPipelines = facts.BuildPipelines;
            row.ReleasePipelines = facts.ReleasePipelines;
            row.Repositories = facts.Repositories;
            row.HadRun = facts.HadRun;
            row.HadWorkItemChange = facts.HadWorkItemChange;
            row.RecentCommits = facts.RecentCommits;
            row.CommitsCap = threshold;
            row.TestCaseType = facts.TestCaseType is null ? null : Truncate(facts.TestCaseType, 256);
            row.ScannedAt = context.Now;
            scan.LastProject = Truncate(name, 256);
            await db.SaveChangesAsync(cancellationToken);
            read++;
        }

        // The pass is complete: drop projects it did not see (deleted or renamed away), then rest until the next pass.
        var passStarted = scan.PassStartedAt!.Value;
        var gone = await db.InventoryProjects
            .Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && row.ScannedAt < passStarted)
            .ToListAsync(cancellationToken);
        db.InventoryProjects.RemoveRange(gone);
        scan.CompletedAt = context.Now;
        scan.PassStartedAt = null;
        scan.LastProject = null;
        await db.SaveChangesAsync(cancellationToken);
        return read;
    }

    private sealed record Facts(
        int? BuildPipelines, int? ReleasePipelines, int? Repositories, bool HadRun, bool HadWorkItemChange, int RecentCommits, string? TestCaseType);

    private static async Task<Facts> ReadProjectAsync(
        CollectorJobContext context, string project, int threshold, DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var client = context.Client;
        var collection = context.Collection;
        var build = Readable(context.Profile, "build");
        var git = Readable(context.Profile, "git");
        var workItems = Readable(context.Profile, "workItems");

        var buildPipelines = build ? await CountAsync(client.GetBuildDefinitionsAsync(collection, project, 200, cancellationToken)) : null;
        var releasePipelines = build ? await TryAsync<int?>(async () => (await client.GetReleaseDefinitionsAsync(collection, project, cancellationToken)).Count) : null;
        var repositories = git ? await TryAsync(() => client.GetRepositoriesAsync(collection, project, cancellationToken)) : null;

        // The cheap checks first: one result at most each.
        var hadRun = build && await TryAsync(async () =>
        {
            await foreach (var _ in client.GetBuildsAsync(collection, project, BuildStatus.Completed, cutoff, 1, cancellationToken))
            {
                return true;
            }
            return false;
        }) == true;
        var since = cutoff.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var hadChange = workItems && await TryAsync(async () => (await client.QueryWiqlAsync(collection, project,
            $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.ChangedDate] >= '{since}'",
            top: 1, timePrecision: true, cancellationToken)).Count > 0) == true;

        // Commits only when nothing cheaper made the project active, and only up to the threshold.
        var commits = 0;
        if (!hadRun && !hadChange && repositories is not null)
        {
            foreach (var repository in repositories.Where(repository => !repository.IsDisabled))
            {
                if (commits >= threshold)
                {
                    break;
                }
                var found = await TryAsync(() => client.GetCommitsAsync(collection, project, repository.Id, cutoff, threshold - commits, cancellationToken));
                // A server that ignored the date filter could return old commits: only those dated after the cutoff count.
                commits += found?.Count(commit => (commit.Committer?.Date ?? commit.Author?.Date) > cutoff) ?? 0;
            }
            commits = Math.Min(commits, threshold);
        }

        var testCaseType = workItems
            ? (await TryAsync(() => client.GetWorkItemTypesAsync(collection, project, cancellationToken)))?
                .FirstOrDefault(type => string.Equals(type.ReferenceName, TestCaseReferenceName, StringComparison.OrdinalIgnoreCase))?.Name
            : null;

        return new Facts(buildPipelines, releasePipelines, repositories?.Count, hadRun, hadChange, commits, testCaseType);
    }

    /// <summary>False when the last Test connection found the area not permitted or not available.</summary>
    private static bool Readable(ConnectionProfile profile, string area) =>
        profile.ProbeAreas.FirstOrDefault(candidate => candidate.Area == area)?.Status is not ("notPermitted" or "notAvailable");

    private static async Task<int?> CountAsync<T>(IAsyncEnumerable<T> items)
    {
        try
        {
            var count = 0;
            await foreach (var _ in items)
            {
                count++;
            }
            return count;
        }
        catch (AdoException error) when (error.Kind is AdoErrorKind.Forbidden or AdoErrorKind.NotFound)
        {
            return null;
        }
    }

    /// <summary>A read the inventory can do without: refused or missing for this project gives null, not a failed run.</summary>
    private static async Task<T?> TryAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (AdoException error) when (error.Kind is AdoErrorKind.Forbidden or AdoErrorKind.NotFound)
        {
            return default;
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
