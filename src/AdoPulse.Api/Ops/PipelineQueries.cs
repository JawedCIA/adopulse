using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>Reads running pipelines for the Pipelines page (F-032).</summary>
public sealed class PipelineQueries(AdoPulseDbContext db, CollectorStatusQuery collector)
{
    /// <summary>Succeeded runs that make up a pipeline's typical duration, and the fewest that count.</summary>
    public const int TypicalSample = 20;
    public const int TypicalMinimum = 3;

    /// <summary>A run is stuck when it has taken more than this many times its typical duration.</summary>
    public const double StuckFactor = 2;

    public async Task<RunningPipelinesResponse> RunningAsync(
        ConnectionProfile profile, IReadOnlyList<string> collections, string? project, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == BuildsJob.JobName)
            .ToList();
        var freshness = new List<CollectionFreshness>();
        var runs = new List<RunningPipeline>();
        var projects = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var collection in collections)
        {
            var asOf = await db.BuildsCaptures.AsNoTracking()
                .Where(capture => capture.ProfileId == profile.Id && capture.Collection == collection)
                .OrderByDescending(capture => capture.CapturedAt)
                .Select(capture => (DateTimeOffset?)capture.CapturedAt)
                .FirstOrDefaultAsync(cancellationToken);
            var status = statuses.FirstOrDefault(candidate => candidate.Collection == collection);
            freshness.Add(new CollectionFreshness(collection, asOf, status?.State ?? "never"));

            projects.UnionWith(await db.CompletedBuilds.AsNoTracking()
                .Where(build => build.ProfileId == profile.Id && build.Collection == collection)
                .Select(build => build.ProjectName)
                .Distinct()
                .ToListAsync(cancellationToken));
            if (asOf is null)
            {
                continue;
            }

            var running = await db.RunningBuilds.AsNoTracking()
                .Where(build => build.ProfileId == profile.Id && build.Collection == collection && build.CapturedAt == asOf)
                .ToListAsync(cancellationToken);
            projects.UnionWith(running.Select(build => build.ProjectName));
            var chosen = running
                .Where(build => string.IsNullOrEmpty(project) || string.Equals(build.ProjectName, project, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var typical = await TypicalDurationsAsync(profile.Id, collection, chosen.Select(build => build.DefinitionId).Distinct().ToList(), cancellationToken);
            runs.AddRange(chosen.Select(build =>
            {
                var elapsed = build.StartTime is { } start ? Math.Max(0, (build.CapturedAt - start).TotalSeconds) : (double?)null;
                var usual = typical.GetValueOrDefault(build.DefinitionId);
                return new RunningPipeline(
                    collection, build.ProjectName, build.DefinitionId, build.DefinitionName, build.BuildId, build.BuildNumber,
                    build.StartTime, elapsed, usual, elapsed is { } took && usual is { } median && took > StuckFactor * median,
                    RunUrl(profile.BaseUrl, collection, build.ProjectName, build.BuildId),
                    [.. build.Stages.OrderBy(stage => stage.Order).Select(stage => new PipelineStage(stage.Name, stage.Order, stage.State, stage.Result))]);
            }));
        }
        var sorted = runs.OrderByDescending(run => run.ElapsedSeconds ?? -1).ThenBy(run => run.BuildId).ToList();
        return new RunningPipelinesResponse(profile.Id, freshness, [.. projects], sorted);
    }

    /// <summary>Per pipeline: the median duration of its last <see cref="TypicalSample"/> succeeded runs.</summary>
    private async Task<Dictionary<int, double?>> TypicalDurationsAsync(
        Guid profileId, string collection, List<int> definitionIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<int, double?>();
        foreach (var definitionId in definitionIds)
        {
            var durations = (await db.CompletedBuilds.AsNoTracking()
                    .Where(build => build.ProfileId == profileId && build.Collection == collection
                        && build.DefinitionId == definitionId && build.Result == "succeeded" && build.StartTime != null)
                    .OrderByDescending(build => build.FinishTime)
                    .Take(TypicalSample)
                    .Select(build => new { build.StartTime, build.FinishTime })
                    .ToListAsync(cancellationToken))
                .Select(build => (build.FinishTime - build.StartTime!.Value).TotalSeconds)
                .ToList();
            result[definitionId] = durations.Count < TypicalMinimum ? null : Median(durations);
        }
        return result;
    }

    public static double Median(IReadOnlyCollection<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>The run's page in Azure DevOps, from the profile's own base URL (never from server text).</summary>
    public static string RunUrl(string baseUrl, string collection, string project, int buildId)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        return $"{baseUrl.TrimEnd('/')}/{Uri.EscapeDataString(collection)}/{Uri.EscapeDataString(project)}/_build/results?buildId={buildId.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
