using AdoPulse.Api.Ops;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Insights;

/// <summary>Reads work item counts (F-040) from the counts table, whichever source filled it.</summary>
public sealed class WorkItemQueries(AdoPulseDbContext db, CollectorStatusQuery collector)
{
    /// <summary>The known categories in workflow order; any other category follows them, by name.</summary>
    private static readonly string[] _categoryOrder = ["Proposed", "InProgress", "Resolved", "Completed", "Removed"];

    /// <summary>A state with no category on record.</summary>
    public const string UnknownCategory = "Unknown";

    /// <summary>The overall source when the projects shown were counted in different ways (F-044).</summary>
    public const string MixedSource = "mixed";

    public async Task<WorkItemsResponse> CountsAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == WorkItemsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        var projects = new List<ProjectWorkItems>();
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var scanned = 0;
        foreach (var collection in collections)
        {
            var scans = await db.WorkItemScans.AsNoTracking()
                .Where(scan => scan.ProfileId == profile.Id && scan.Collection == collection)
                .ToListAsync(cancellationToken);
            var counts = await db.WorkItemCounts.AsNoTracking()
                .Where(count => count.ProfileId == profile.Id && count.Collection == collection)
                .ToListAsync(cancellationToken);
            var categories = (await db.WorkItemStateCategories.AsNoTracking()
                    .Where(category => category.ProfileId == profile.Id && category.Collection == collection)
                    .ToListAsync(cancellationToken))
                .ToDictionary(category => (category.Project, category.Type, category.State), category => category.Category);

            // As of the newest count, or (for projects with no work items yet counted) the newest scan.
            var asOf = counts.Count > 0
                ? counts.Max(count => count.ComputedAt)
                : scans.Count > 0 ? scans.Max(scan => scan.LastPassCompletedAt ?? scan.PassStartedAt) : (DateTimeOffset?)null;
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));

            names.UnionWith(scans.Select(scan => scan.Project));
            foreach (var scan in scans.Where(scan =>
                string.IsNullOrEmpty(project) || string.Equals(scan.Project, project, StringComparison.OrdinalIgnoreCase)))
            {
                if (!scan.FirstPassCompleted)
                {
                    scanned += scan.PassScanned;
                }
                var types = counts
                    .Where(count => count.Project == scan.Project)
                    .GroupBy(count => count.Type)
                    .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(group =>
                    {
                        var states = group
                            .Select(count => new StateCount(count.State, categories.GetValueOrDefault((scan.Project, group.Key, count.State), UnknownCategory), count.Count))
                            .OrderBy(state => CategoryRank(state.Category)).ThenBy(state => state.Category, StringComparer.Ordinal)
                            .ThenBy(state => state.State, StringComparer.OrdinalIgnoreCase)
                            .ToList();
                        return new TypeCounts(group.Key, states.Sum(state => state.Count), Totals(states), states);
                    })
                    .ToList();
                var all = types.SelectMany(type => type.States).ToList();
                projects.Add(new ProjectWorkItems(collection, scan.Project, all.Sum(state => state.Count), scan.FirstPassCompleted, scan.Source, Totals(all), types));
            }
        }
        var sorted = projects.OrderBy(item => item.Project, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Collection, StringComparer.Ordinal).ToList();
        var every = sorted.SelectMany(item => item.Types).SelectMany(type => type.States).ToList();
        var sources = sorted.Select(item => item.Source).Distinct(StringComparer.Ordinal).ToList();
        var source = sources.Count switch
        {
            0 => null,
            1 => sources[0],
            _ => MixedSource,
        };
        return new WorkItemsResponse(
            profile.Id, freshness, [.. names], every.Sum(state => state.Count),
            sorted.All(item => item.Complete), scanned, source, Totals(every), sorted);
    }

    private static int CategoryRank(string category)
    {
        var index = Array.IndexOf(_categoryOrder, category);
        return index < 0 ? _categoryOrder.Length : index;
    }

    /// <summary>Totals per category, known categories first in workflow order, then the rest by name.</summary>
    private static List<CategoryCount> Totals(IEnumerable<StateCount> states) =>
        [.. states
            .GroupBy(state => state.Category)
            .Select(group => new CategoryCount(group.Key, group.Sum(state => state.Count)))
            .OrderBy(total => CategoryRank(total.Category))
            .ThenBy(total => total.Category, StringComparer.Ordinal)];
}
