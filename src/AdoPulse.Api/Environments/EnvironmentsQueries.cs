using System.Globalization;
using AdoPulse.Api.Ops;
using AdoPulse.Api.Trends;
using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Environments;

/// <summary>Deployments per environment (F-067), from the environments job's records.</summary>
public sealed class EnvironmentsQueries(AdoPulseDbContext db, CollectorStatusQuery collector, TimeProvider time)
{
    private static readonly StringComparer _names = StringComparer.OrdinalIgnoreCase;

    /// <summary>A finished deployment: every result but canceled and skipped.</summary>
    private static bool Counts(EnvironmentDeployment deployment) => deployment.Result is not ("canceled" or "skipped");

    private static bool Succeeded(EnvironmentDeployment deployment) => deployment.Result is "succeeded" or "succeededWithIssues" or "partiallySucceeded";

    /// <summary>The kinds the kind filter takes.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["all", EnvironmentKinds.Yaml, EnvironmentKinds.Release];

    public async Task<EnvironmentsResponse> GetAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string window, string? project, string? environment, string kind,
        CancellationToken cancellationToken, string? tier = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var now = time.GetUtcNow();
        var from = now.AddDays(-TrendsQueries.Windows[window]);
        var day = from.UtcDateTime.Date;
        var firstWeek = new DateTimeOffset(day.AddDays(-(((int)day.DayOfWeek + 6) % 7)), TimeSpan.Zero);

        var tiers = await EnvironmentTiers.Resolver.LoadAsync(db, profile.Id, cancellationToken);
        var allScans = await db.EnvironmentScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection))
            .ToListAsync(cancellationToken);
        var scans = allScans
            .Where(scan => kind == "all" || scan.Kind == kind)
            .Where(scan => string.IsNullOrEmpty(tier) || tiers.TierOf(scan.Environment) == tier)
            .Where(scan => string.IsNullOrEmpty(project) || _names.Equals(scan.Project, project))
            .Where(scan => string.IsNullOrEmpty(environment) || _names.Equals(scan.Environment, environment))
            .ToList();
        var ids = scans.Select(scan => scan.EnvironmentId).Distinct().ToList();
        var deployments = await db.EnvironmentDeployments.AsNoTracking()
            .Where(deployment => deployment.ProfileId == profile.Id && collections.Contains(deployment.Collection) && ids.Contains(deployment.EnvironmentId))
            .ToListAsync(cancellationToken);
        var byEnvironment = deployments.ToLookup(deployment => (deployment.Collection, deployment.Kind, deployment.EnvironmentId));

        var summaries = scans.Select(scan =>
            {
                var all = byEnvironment[(scan.Collection, scan.Kind, scan.EnvironmentId)].ToList();
                var counted = all.Where(deployment => deployment.FinishTime >= from && Counts(deployment)).ToList();
                var successes = counted.Where(Succeeded).Select(deployment => deployment.FinishTime).Order().ToList();
                var gaps = successes.Zip(successes.Skip(1), (earlier, later) => (later - earlier).TotalHours).ToList();
                var last = all.MaxBy(deployment => deployment.FinishTime);
                return new EnvironmentSummary(scan.Collection, scan.Project, scan.Kind, scan.EnvironmentId, scan.Environment, counted.Count,
                    counted.Count == 0 ? null : (double)successes.Count / counted.Count,
                    last is null ? null : new LastDeployment(last.FinishTime, last.Pipeline, last.Result),
                    Median(gaps), scan.Rank, scan.ReleasePipeline, tiers.TierOf(scan.Environment));
            })
            .OrderByDescending(summary => summary.Deployments).ThenBy(summary => summary.Project, _names).ThenBy(summary => summary.Name, _names)
            .ToList();

        var weeks = new List<DateTimeOffset>();
        for (var start = firstWeek; start <= now; start = start.AddDays(7))
        {
            weeks.Add(start);
        }
        var names = scans.GroupBy(scan => scan.Environment, _names)
            .Select(group =>
            {
                var keys = group.Select(scan => (scan.Collection, scan.Kind, scan.EnvironmentId)).ToHashSet();
                var counted = keys.SelectMany(key => byEnvironment[key]).Where(Counts).ToList();
                var inWindow = counted.Where(deployment => deployment.FinishTime >= from).ToList();
                var weekly = weeks.Select(start => counted.Count(deployment => deployment.FinishTime >= start && deployment.FinishTime < start.AddDays(7))).ToList();
                return new EnvironmentNameSummary(Spelling(group.Select(scan => scan.Environment)), keys.Count, inWindow.Count,
                    inWindow.Count == 0 ? null : (double)inWindow.Count(Succeeded) / inWindow.Count, weekly);
            })
            .OrderByDescending(name => name.Deployments).ThenBy(name => name.Name, _names)
            .ToList();

        var environmentNames = allScans
            .Where(scan => string.IsNullOrEmpty(project) || _names.Equals(scan.Project, project))
            .GroupBy(scan => scan.Environment, _names).Select(group => Spelling(group.Select(scan => scan.Environment)))
            .Order(_names).ToList();
        var projects = allScans.Select(scan => scan.Project).Distinct(_names).Order(_names).ToList();
        var flows = summaries
            .GroupBy(summary => (summary.Collection, Project: summary.Project.ToUpperInvariant(), summary.Kind, summary.ReleasePipeline))
            .Select(group =>
            {
                var first = group.First();
                var yaml = first.Kind == EnvironmentKinds.Yaml;
                var stages = yaml
                    ? group.OrderBy(stage => EnvironmentTiers.Rank(stage.Tier)).ThenBy(stage => EnvironmentTiers.Of(stage.Name)).ThenBy(stage => stage.Name, _names).ToList()
                    : group.OrderBy(stage => stage.Rank ?? int.MaxValue).ThenBy(stage => stage.Name, _names).ToList();
                return new EnvironmentFlow(first.Collection, first.Project, first.Kind, first.ReleasePipeline, yaml, stages);
            })
            .OrderBy(flow => flow.Project, _names).ThenBy(flow => flow.Kind == EnvironmentKinds.Yaml ? 0 : 1).ThenBy(flow => flow.Pipeline, _names)
            .ToList();
        var tierSummaries = scans.GroupBy(scan => tiers.TierOf(scan.Environment))
            .Select(group =>
            {
                var keys = group.Select(scan => (scan.Collection, scan.Kind, scan.EnvironmentId)).ToHashSet();
                var counted = keys.SelectMany(key => byEnvironment[key]).Where(Counts).ToList();
                var inWindow = counted.Where(deployment => deployment.FinishTime >= from).ToList();
                var weekly = weeks.Select(start => counted.Count(deployment => deployment.FinishTime >= start && deployment.FinishTime < start.AddDays(7))).ToList();
                return new EnvironmentTierSummary(group.Key, keys.Count, inWindow.Count,
                    inWindow.Count == 0 ? null : (double)inWindow.Count(Succeeded) / inWindow.Count, weekly);
            })
            .OrderBy(summary => EnvironmentTiers.Rank(summary.Tier))
            .ToList();
        return new EnvironmentsResponse(profile.Id, await FreshnessAsync(profile, collections, allScans, cancellationToken), window, summaries, names,
            [.. weeks.Select(start => start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))], environmentNames, projects, flows,
            profile.Collections, tierSummaries);
    }

    /// <summary>The most used spelling of a name; on a tie, the first in ordinal order.</summary>
    private static string Spelling(IEnumerable<string> spellings) =>
        spellings.GroupBy(spelling => spelling, StringComparer.Ordinal)
            .OrderByDescending(group => group.Count()).ThenBy(group => group.Key, StringComparer.Ordinal).First().Key;

    private static double? Median(List<double> values)
    {
        if (values.Count == 0)
        {
            return null;
        }
        values.Sort();
        var middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    /// <summary>Per collection: when the environments job last read an environment in full, and the job's state.</summary>
    private async Task<List<CollectionFreshness>> FreshnessAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, List<EnvironmentScan> scans, CancellationToken cancellationToken)
    {
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == EnvironmentsJob.JobName)
            .ToList();
        return [.. collections.Select(collection => new CollectionFreshness(collection,
            scans.Where(scan => scan.Collection == collection).Max(scan => scan.ReadAt),
            statuses.FirstOrDefault(status => status.Collection == collection)?.State ?? "never"))];
    }
}
