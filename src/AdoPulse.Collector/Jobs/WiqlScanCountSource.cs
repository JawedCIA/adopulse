using System.Globalization;
using System.Text.Json;
using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Work item counts from WIQL (F-040), for any process and any number of work items. Per project, each run
/// either continues the full pass (work items by id, in order, from where the last run stopped) or, between
/// passes, reads the items changed since the last run; then recomputes the counts by type and state. A full
/// pass runs daily and, once it reaches the end, drops the rows it did not see (deleted or moved items). Each
/// run reads at most <see cref="WorkItemsJobSettings.MaxItemsPerProjectPerRun"/> items per project, so a huge
/// project is read over several runs. Only id, project, type, state, and changed date are kept: no titles, no
/// people.
/// </summary>
public sealed class WiqlScanCountSource(IOptions<CollectorOptions> options) : IWorkItemCountSource
{
    public const string SourceName = "wiql";

    public string Name => SourceName;

    /// <summary>How often a full pass starts again.</summary>
    public static readonly TimeSpan FullPassEvery = TimeSpan.FromHours(24);

    /// <summary>The most ids one WIQL query asks for (the server's result limit is 20,000).</summary>
    public const int MaxIdsPerQuery = 20_000;

    /// <summary>Changed items are read from a little before the last run, so a change saved meanwhile is not missed.</summary>
    public static readonly TimeSpan ChangeOverlap = TimeSpan.FromMinutes(2);

    private static readonly string[] _fields =
        ["System.Id", "System.TeamProject", "System.WorkItemType", "System.State", "System.ChangedDate"];

    public async Task<int> RefreshAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outOfTime);
        var read = await ScanAsync(context, project, outOfTime, cancellationToken);
        await RecountAsync(context, project, cancellationToken);
        return read;
    }

    private async Task<int> ScanAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var budget = options.Value.Jobs.WorkItems.MaxItemsPerProjectPerRun;
        var scan = await context.Db.WorkItemScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (scan is null)
        {
            scan = new WorkItemScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                PassId = Guid.NewGuid(),
                PassStartedAt = context.Now,
            };
            context.Db.WorkItemScans.Add(scan);
        }

        var passInProgress = scan.LastPassCompletedAt is null || scan.PassStartedAt > scan.LastPassCompletedAt;
        if (!passInProgress && context.Now - scan.LastPassCompletedAt!.Value >= FullPassEvery)
        {
            // Time for a new full pass.
            scan.PassId = Guid.NewGuid();
            scan.PassStartedAt = context.Now;
            scan.PassPosition = 0;
            scan.PassScanned = 0;
            passInProgress = true;
        }

        await context.Db.SaveChangesAsync(cancellationToken);
        return passInProgress
            ? await ContinuePassAsync(context, project, scan, budget, outOfTime, cancellationToken)
            : await ReadChangesAsync(context, project, scan, budget, outOfTime, cancellationToken);
    }

    /// <summary>Work items by id from where the pass stopped; at the end, items the pass did not see are dropped.</summary>
    private static async Task<int> ContinuePassAsync(
        CollectorJobContext context, string project, WorkItemScan scan, int budget, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var read = 0;
        while (budget > 0 && !outOfTime())
        {
            var top = Math.Min(MaxIdsPerQuery, budget);
            var ids = await context.Client.QueryWiqlAsync(
                context.Collection, project,
                $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Id] > {scan.PassPosition.ToString(CultureInfo.InvariantCulture)} ORDER BY [System.Id]",
                top, timePrecision: false, cancellationToken);
            // Read 200 at a time and save the position with each batch, so a run stopped by its time limit
            // (or a failure) loses at most one batch.
            var stopped = false;
            foreach (var batch in ids.Chunk(AdoClient.MaxWorkItemsPerRead))
            {
                if (outOfTime())
                {
                    stopped = true;
                    break;
                }
                scan.PassScanned += await ReadAndStoreAsync(context, batch, scan.PassId, cancellationToken);
                scan.PassPosition = batch.Max();
                read += batch.Length;
                await context.Db.SaveChangesAsync(cancellationToken);
            }
            if (stopped)
            {
                // Out of time partway through the page: the next run continues from the position saved.
                break;
            }
            budget -= ids.Count;
            if (ids.Count < top)
            {
                // The end of the project: whatever this pass did not see is gone.
                await context.Db.WorkItemRecords
                    .Where(item => item.ProfileId == context.Profile.Id && item.Collection == context.Collection
                        && item.Project == project && item.SeenInPass != scan.PassId)
                    .ExecuteDeleteAsync(cancellationToken);
                scan.FirstPassCompleted = true;
                scan.LastPassCompletedAt = context.Now;
                scan.ChangedSince = scan.PassStartedAt - ChangeOverlap;
                scan.PassPosition = 0;
            }
            await context.Db.SaveChangesAsync(cancellationToken);
            if (ids.Count < top)
            {
                break;
            }
        }
        return read;
    }

    /// <summary>Between passes: the work items changed since the last run.</summary>
    private static async Task<int> ReadChangesAsync(
        CollectorJobContext context, string project, WorkItemScan scan, int budget, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var since = (scan.ChangedSince ?? scan.PassStartedAt).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        var position = 0;
        var read = 0;
        while (budget > 0 && !outOfTime())
        {
            var top = Math.Min(MaxIdsPerQuery, budget);
            var ids = await context.Client.QueryWiqlAsync(
                context.Collection, project,
                $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.ChangedDate] >= '{since}' " +
                $"AND [System.Id] > {position.ToString(CultureInfo.InvariantCulture)} ORDER BY [System.Id]",
                top, timePrecision: true, cancellationToken);
            await ReadAndStoreAsync(context, ids, pass: null, cancellationToken);
            read += ids.Count;
            budget -= ids.Count;
            if (ids.Count < top)
            {
                // Everything changed was read: the next run starts from (a little before) this one.
                scan.ChangedSince = context.Now - ChangeOverlap;
                await context.Db.SaveChangesAsync(cancellationToken);
                return read;
            }
            position = ids.Max();
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        // Out of budget: keep the same starting time, so the next run reads the rest.
        return read;
    }

    /// <summary>
    /// Reads the work items in batches and adds or updates their rows. A full pass marks them seen by
    /// <paramref name="pass"/>; a change read keeps the pass that last saw them. Returns the items found.
    /// </summary>
    private static async Task<int> ReadAndStoreAsync(CollectorJobContext context, IReadOnlyList<int> ids, Guid? pass, CancellationToken cancellationToken)
    {
        var found = 0;
        foreach (var batch in ids.Chunk(AdoClient.MaxWorkItemsPerRead))
        {
            var items = await context.Client.GetWorkItemsAsync(context.Collection, batch, _fields, cancellationToken);
            var itemIds = items.Select(item => item.Id).ToList();
            var existing = await context.Db.WorkItemRecords
                .Where(record => record.ProfileId == context.Profile.Id && record.Collection == context.Collection && itemIds.Contains(record.ItemId))
                .ToDictionaryAsync(record => record.ItemId, cancellationToken);
            foreach (var item in items)
            {
                if (Text(item, "System.TeamProject") is not { } itemProject
                    || Text(item, "System.WorkItemType") is not { } type
                    || Text(item, "System.State") is not { } state)
                {
                    continue;
                }
                var changed = Text(item, "System.ChangedDate") is { } text
                    && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
                    ? parsed
                    : context.Now;
                if (!existing.TryGetValue(item.Id, out var record))
                {
                    record = new WorkItemRecord
                    {
                        ProfileId = context.Profile.Id,
                        Collection = context.Collection,
                        ItemId = item.Id,
                        Project = "",
                        Type = "",
                        State = "",
                        SeenInPass = pass ?? Guid.Empty,
                    };
                    context.Db.WorkItemRecords.Add(record);
                }
                record.Project = Truncate(itemProject, 256);
                record.Type = Truncate(type, 256);
                record.State = Truncate(state, 256);
                record.ChangedDate = changed;
                if (pass is { } current)
                {
                    record.SeenInPass = current;
                }
                found++;
            }
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return found;
    }

    /// <summary>Counts by type and state for the project, from its rows.</summary>
    private static async Task RecountAsync(CollectorJobContext context, string project, CancellationToken cancellationToken)
    {
        var counts = await context.Db.WorkItemRecords
            .Where(item => item.ProfileId == context.Profile.Id && item.Collection == context.Collection && item.Project == project)
            .GroupBy(item => new { item.Type, item.State })
            .Select(group => new { group.Key.Type, group.Key.State, Count = group.Count() })
            .ToListAsync(cancellationToken);
        await context.Db.WorkItemCounts
            .Where(count => count.ProfileId == context.Profile.Id && count.Collection == context.Collection && count.Project == project)
            .ExecuteDeleteAsync(cancellationToken);
        context.Db.WorkItemCounts.AddRange(counts.Select(count => new WorkItemCount
        {
            ProfileId = context.Profile.Id,
            Collection = context.Collection,
            Project = Truncate(project, 256),
            Type = count.Type,
            State = count.State,
            Count = count.Count,
            ComputedAt = context.Now,
        }));
        await context.Db.SaveChangesAsync(cancellationToken);
    }

    private static string? Text(WorkItem item, string field) =>
        item.Fields is not null && item.Fields.TryGetValue(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>Server text is kept to the column's length rather than failing the whole run.</summary>
    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
