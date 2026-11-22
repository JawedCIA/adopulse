using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Deployments to environments (F-067), per project and environment (Environments - List, then Environment Deployment
/// Records - List, pages of 100). Records come newest first (not documented; see docs/MOCK-ADO.md), so a read stops at
/// a page holding no new record, unless the environment still has a backlog (a read cut short by the cap or the time
/// limit) or the records were not newest first, when it reads on. A read ends at a record finished before
/// <see cref="LookBack"/> or at the last page, which closes the backlog. Finished records are stored (environment,
/// pipeline, stage, result, times; no person); at most <see cref="EnvironmentsJobSettings.MaxRecordsPerRun"/> newly
/// stored per run, for YAML and again for classic releases, so neither kind's history holds the other back. An environment or project that cannot be read is skipped this run. A run stops starting reads at
/// <see cref="TimeShare"/> of the run time limit and succeeds. The item count is records newly stored.
/// <para>
/// Classic release pipelines, per project after its environments: Release Definitions - List gives each pipeline's
/// stages and their order (rank); a project without one is not asked for deployments. Deployments - List is read
/// oldest first by start time from the project's position (<see cref="ReleaseScan.ReadFrom"/>, first <see cref="LookBack"/>
/// ago), each next page from the last start time read (ids already stored are dropped), as Learn does not say how a
/// continuation token is returned. Finished ones are stored (succeeded, partiallySucceeded, failed, matched ignoring
/// case); the position never passes a deployment started less than <see cref="RunningHold"/> ago that is still running,
/// so it is stored once it finishes. A refused release read skips only the project's releases.
/// </para>
/// </summary>
public sealed class EnvironmentsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "environments";

    public const double TimeShare = 0.75;

    public const int PageSize = 100;

    /// <summary>How far back deployments are kept by the first run.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(90);

    /// <summary>How long a running classic deployment holds the read position back; one running longer is given up.</summary>
    public static readonly TimeSpan RunningHold = TimeSpan.FromDays(1);

    private static readonly string[] _releaseFinished = ["succeeded", "partiallySucceeded", "failed"];

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.Environments;

    public string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "build")?.Status switch
        {
            "notPermitted" => "Pipelines are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Pipelines are not available on this server (from the last Test connection).",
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

        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        bool OutOfTime() => time.GetElapsedTime(started) >= allowed;

        var budget = options.Value.Jobs.Environments.MaxRecordsPerRun;
        var stored = 0;
        var releasesStored = 0;
        foreach (var project in projects)
        {
            if (OutOfTime() || (stored >= budget && releasesStored >= budget))
            {
                break;
            }
            IReadOnlyList<EnvironmentInstance> environments;
            try
            {
                environments = await context.Client.GetEnvironmentsAsync(context.Collection, project, PageSize, cancellationToken);
            }
            catch (AdoException)
            {
                environments = [];
            }
            foreach (var environment in environments.Where(environment => !string.IsNullOrEmpty(environment.Name)))
            {
                var scan = await ScanAsync(context, project, environment, cancellationToken);
                if (OutOfTime() || stored >= budget)
                {
                    // Not read this run: whatever came since waits for the next.
                    continue;
                }
                try
                {
                    stored += await ReadAsync(context, project, scan, budget - stored, OutOfTime, cancellationToken);
                }
                catch (AdoException)
                {
                    // Skipped this run; its backlog state stays, so nothing is lost.
                }
                await context.Db.SaveChangesAsync(cancellationToken);
            }
            if (OutOfTime() || releasesStored >= budget)
            {
                continue;
            }
            try
            {
                releasesStored += await ReadReleasesAsync(context, project, budget - releasesStored, OutOfTime, cancellationToken);
            }
            catch (AdoException)
            {
                // The project's releases are skipped this run; their position stays.
            }
        }
        return stored + releasesStored;
    }

    /// <summary>The project's classic release stages, then its deployments from its position; returns how many were stored.</summary>
    private static async Task<int> ReadReleasesAsync(
        CollectorJobContext context, string project, int budget, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var definitions = await context.Client.GetReleaseDefinitionsAsync(context.Collection, project, cancellationToken);
        if (definitions.Count == 0)
        {
            return 0;
        }
        var stages = new Dictionary<int, EnvironmentScan>();
        foreach (var definition in definitions)
        {
            foreach (var stage in (definition.Environments ?? []).Where(stage => !string.IsNullOrEmpty(stage.Name)))
            {
                stages[stage.Id] = await StageAsync(context, project, stage.Id, stage.Name!, stage.Rank, definition.Id, definition.Name, cancellationToken);
            }
        }

        var position = await context.Db.ReleaseScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection && candidate.Project == project,
            cancellationToken);
        if (position is null)
        {
            position = new ReleaseScan { ProfileId = context.Profile.Id, Collection = context.Collection, Project = Truncate(project, 256), ReadFrom = context.Now - LookBack };
            context.Db.ReleaseScans.Add(position);
        }

        var stored = 0;
        var from = position.ReadFrom;
        DateTimeOffset? hold = null;
        var seen = new HashSet<int>();
        while (true)
        {
            if (outOfTime() || stored >= budget)
            {
                break;
            }
            var page = await context.Client.GetReleaseDeploymentsAsync(context.Collection, project, from, PageSize, cancellationToken);
            var started = page.Where(deployment => deployment.StartedOn is not null && seen.Add(deployment.Id)).ToList();
            foreach (var running in started.Where(deployment => !Finished(deployment) && deployment.StartedOn >= context.Now - RunningHold))
            {
                hold = hold is { } earlier && earlier < running.StartedOn!.Value ? earlier : running.StartedOn;
            }
            stored += await StoreReleasesAsync(context, project, stages, [.. started.Where(Finished)], budget - stored, cancellationToken);

            var last = page.Where(deployment => deployment.StartedOn is not null).Select(deployment => deployment.StartedOn!.Value).DefaultIfEmpty(from).Max();
            if (page.Count < PageSize)
            {
                position.ReadAt = context.Now;
                from = last;
                break;
            }
            // A full page that all started at the same moment would come back again: step past that moment.
            from = last > from ? last : from.AddMilliseconds(1);
        }
        position.ReadFrom = hold is { } held && held < from ? held : from;
        await context.Db.SaveChangesAsync(cancellationToken);
        return stored;
    }

    private static bool Finished(ReleaseDeploymentRecord deployment) =>
        deployment.CompletedOn is not null && _releaseFinished.Contains(deployment.DeploymentStatus, StringComparer.OrdinalIgnoreCase);

    /// <summary>A classic stage's scan, created on first sight; its name, order, and pipeline follow the server.</summary>
    private static async Task<EnvironmentScan> StageAsync(
        CollectorJobContext context, string project, int id, string stageName, int? rank, int? pipelineId, string? pipelineName,
        CancellationToken cancellationToken)
    {
        var name = Truncate(stageName, 256);
        var scan = await context.Db.EnvironmentScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection
                && candidate.Kind == EnvironmentKinds.Release && candidate.EnvironmentId == id,
            cancellationToken);
        if (scan is null)
        {
            scan = new EnvironmentScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                Kind = EnvironmentKinds.Release,
                EnvironmentId = id,
                Environment = name,
                BacklogOpen = false,
            };
            context.Db.EnvironmentScans.Add(scan);
        }
        else if (scan.Environment != name)
        {
            scan.Environment = name;
            await context.Db.EnvironmentDeployments
                .Where(deployment => deployment.ProfileId == context.Profile.Id && deployment.Collection == context.Collection
                    && deployment.Kind == EnvironmentKinds.Release && deployment.EnvironmentId == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(deployment => deployment.Environment, name), cancellationToken);
        }
        scan.Rank = rank ?? scan.Rank;
        scan.ReleasePipelineId = pipelineId ?? scan.ReleasePipelineId;
        scan.ReleasePipeline = pipelineName is null ? scan.ReleasePipeline : Truncate(pipelineName, 256);
        scan.SeenAt = context.Now;
        scan.ReadAt = context.Now;
        await context.Db.SaveChangesAsync(cancellationToken);
        return scan;
    }

    /// <summary>Stores the finished deployments not stored yet, at most <paramref name="budget"/>.</summary>
    private static async Task<int> StoreReleasesAsync(
        CollectorJobContext context, string project, Dictionary<int, EnvironmentScan> stages, List<ReleaseDeploymentRecord> finished, int budget,
        CancellationToken cancellationToken)
    {
        if (finished.Count == 0)
        {
            return 0;
        }
        var ids = finished.Select(deployment => (long)deployment.Id).ToList();
        var known = await context.Db.EnvironmentDeployments
            .Where(deployment => deployment.ProfileId == context.Profile.Id && deployment.Collection == context.Collection
                && deployment.Kind == EnvironmentKinds.Release && ids.Contains(deployment.RecordId))
            .Select(deployment => deployment.RecordId)
            .ToListAsync(cancellationToken);
        var fresh = finished.Where(deployment => !known.Contains(deployment.Id)).Take(budget).ToList();
        foreach (var deployment in fresh)
        {
            // A stage the definitions did not list (a deleted pipeline, say) is recorded from the deployment itself.
            if (!stages.TryGetValue(deployment.DefinitionEnvironmentId, out var stage))
            {
                stage = await StageAsync(context, project, deployment.DefinitionEnvironmentId,
                    deployment.ReleaseEnvironment?.Name ?? $"Stage {deployment.DefinitionEnvironmentId}", null,
                    deployment.ReleaseDefinition?.Id, deployment.ReleaseDefinition?.Name, cancellationToken);
                stages[deployment.DefinitionEnvironmentId] = stage;
            }
            context.Db.EnvironmentDeployments.Add(new EnvironmentDeployment
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                Kind = EnvironmentKinds.Release,
                EnvironmentId = deployment.DefinitionEnvironmentId,
                Environment = stage.Environment,
                RecordId = deployment.Id,
                PipelineId = deployment.ReleaseDefinition?.Id,
                Pipeline = Truncate(deployment.ReleaseDefinition?.Name ?? "", 256),
                StageName = stage.Environment,
                Result = _releaseFinished.First(status => status.Equals(deployment.DeploymentStatus, StringComparison.OrdinalIgnoreCase)),
                QueueTime = deployment.QueuedOn,
                StartTime = deployment.StartedOn,
                FinishTime = deployment.CompletedOn!.Value,
            });
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return fresh.Count;
    }

    /// <summary>The environment's scan, created on first sight; its name follows a rename.</summary>
    private static async Task<EnvironmentScan> ScanAsync(
        CollectorJobContext context, string project, EnvironmentInstance environment, CancellationToken cancellationToken)
    {
        var name = Truncate(environment.Name!, 256);
        var scan = await context.Db.EnvironmentScans.SingleOrDefaultAsync(
            candidate => candidate.ProfileId == context.Profile.Id && candidate.Collection == context.Collection
                && candidate.Kind == EnvironmentKinds.Yaml && candidate.EnvironmentId == environment.Id,
            cancellationToken);
        if (scan is null)
        {
            scan = new EnvironmentScan
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                EnvironmentId = environment.Id,
                Environment = name,
            };
            context.Db.EnvironmentScans.Add(scan);
        }
        else if (scan.Environment != name)
        {
            scan.Environment = name;
            await context.Db.EnvironmentDeployments
                .Where(deployment => deployment.ProfileId == context.Profile.Id && deployment.Collection == context.Collection
                    && deployment.Kind == EnvironmentKinds.Yaml && deployment.EnvironmentId == environment.Id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(deployment => deployment.Environment, name), cancellationToken);
        }
        scan.SeenAt = context.Now;
        await context.Db.SaveChangesAsync(cancellationToken);
        return scan;
    }

    /// <summary>Reads the environment's records, newest first, and stores the new finished ones; returns how many.</summary>
    private static async Task<int> ReadAsync(
        CollectorJobContext context, string project, EnvironmentScan scan, int budget, Func<bool> outOfTime, CancellationToken cancellationToken)
    {
        var since = context.Now - LookBack;
        var stored = 0;
        var newestFirst = true;
        long? previous = null;
        var page = new List<EnvironmentDeploymentRecord>(PageSize);
        var reachedEnd = true;

        await using var records = context.Client.GetDeploymentRecordsAsync(context.Collection, project, scan.EnvironmentId, PageSize, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            // Pages are taken PageSize records at a time, as the server sends them.
            page.Clear();
            if (outOfTime() || stored >= budget)
            {
                reachedEnd = false;
                break;
            }
            var ended = false;
            var tooOld = false;
            while (page.Count < PageSize)
            {
                if (!await records.MoveNextAsync())
                {
                    ended = true;
                    break;
                }
                var record = records.Current;
                if (previous is { } last && record.Id > last)
                {
                    newestFirst = false;
                }
                previous = record.Id;
                if (record.FinishTime is { } finished && finished < since)
                {
                    if (newestFirst)
                    {
                        tooOld = true;
                        break;
                    }
                    continue;
                }
                page.Add(record);
            }

            var (added, anyNew) = await StoreAsync(context, project, scan, page, budget - stored, cancellationToken);
            stored += added;
            if (ended || tooOld)
            {
                break;
            }
            if (!anyNew && !scan.BacklogOpen && newestFirst)
            {
                // Caught up: everything from here on is already stored.
                break;
            }
        }

        if (reachedEnd)
        {
            scan.BacklogOpen = false;
            scan.ReadAt = context.Now;
        }
        else
        {
            scan.BacklogOpen = true;
        }
        return stored;
    }

    /// <summary>Stores the page's finished records that are not stored yet, at most <paramref name="budget"/>.</summary>
    private static async Task<(int Added, bool AnyNew)> StoreAsync(
        CollectorJobContext context, string project, EnvironmentScan scan, List<EnvironmentDeploymentRecord> page, int budget, CancellationToken cancellationToken)
    {
        var finished = page.Where(record => record.FinishTime is not null && !string.IsNullOrEmpty(record.Result)).ToList();
        if (finished.Count == 0)
        {
            return (0, false);
        }
        var ids = finished.Select(record => record.Id).ToList();
        var known = await context.Db.EnvironmentDeployments
            .Where(deployment => deployment.ProfileId == context.Profile.Id && deployment.Collection == context.Collection
                && deployment.Kind == EnvironmentKinds.Yaml && deployment.EnvironmentId == scan.EnvironmentId && ids.Contains(deployment.RecordId))
            .Select(deployment => deployment.RecordId)
            .ToListAsync(cancellationToken);
        var fresh = finished.Where(record => !known.Contains(record.Id)).DistinctBy(record => record.Id).ToList();
        foreach (var record in fresh.Take(budget))
        {
            context.Db.EnvironmentDeployments.Add(new EnvironmentDeployment
            {
                ProfileId = context.Profile.Id,
                Collection = context.Collection,
                Project = Truncate(project, 256),
                EnvironmentId = scan.EnvironmentId,
                Environment = scan.Environment,
                RecordId = record.Id,
                PipelineId = record.Definition?.Id,
                Pipeline = Truncate(record.Definition?.Name ?? "", 256),
                StageName = record.StageName is null ? null : Truncate(record.StageName, 256),
                Result = Truncate(record.Result!, 32),
                QueueTime = record.QueueTime,
                StartTime = record.StartTime,
                FinishTime = record.FinishTime!.Value,
            });
        }
        await context.Db.SaveChangesAsync(cancellationToken);
        return (Math.Min(fresh.Count, budget), fresh.Count > 0);
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
