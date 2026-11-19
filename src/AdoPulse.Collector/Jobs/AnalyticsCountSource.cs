using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Work item counts from Analytics (F-044): one aggregated OData query per project
/// (<c>WorkItems?$apply=groupby((WorkItemType, State), aggregate($count as Count))</c>), so the server counts and
/// nothing is read item by item. The project is counted completely in one run. An OData error fails the run with
/// its message. The item count is work items counted.
/// </summary>
public sealed class AnalyticsCountSource : IWorkItemCountSource
{
    public const string SourceName = "analytics";

    public string Name => SourceName;

    public async Task<int> RefreshAsync(CollectorJobContext context, string project, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var rows = await context.Client.CountWorkItemsByTypeAndStateAsync(context.Collection, project, cancellationToken);
        var counts = rows
            .Where(row => !string.IsNullOrEmpty(row.WorkItemType) && !string.IsNullOrEmpty(row.State) && row.Count > 0)
            .GroupBy(row => (Type: Truncate(row.WorkItemType!, 256), State: Truncate(row.State!, 256)))
            .Select(group => (group.Key.Type, group.Key.State, Count: group.Sum(row => row.Count)))
            .ToList();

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

        var scan = await context.Db.WorkItemScans.SingleAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        scan.FirstPassCompleted = true;
        scan.LastPassCompletedAt = context.Now;
        scan.PassScanned = 0;
        await context.Db.SaveChangesAsync(cancellationToken);
        return counts.Sum(count => count.Count);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
