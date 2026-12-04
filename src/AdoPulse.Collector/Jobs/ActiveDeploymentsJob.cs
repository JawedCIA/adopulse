using AdoPulse.AzureDevOps;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Jobs;

/// <summary>
/// Deployments not finished yet (F-088), per collection and project, from what the environments job (F-067) found. A
/// project with a classic release pipeline gets two reads of Deployments - List: deploymentStatus=inProgress, and
/// deploymentStatus=notDeployed modified in the last day, keeping those whose operation status is a waiting one. Each
/// YAML environment of the project with a deployment stored in the last <see cref="RecentDays"/> days gets one read of
/// its newest <see cref="RecordsPerEnvironment"/> deployment records, keeping those without a finish time (in progress
/// when started, waiting when not). A project's rows are replaced in one save once all its reads succeed; a read that is
/// gone or not permitted counts as nothing unfinished, and any other error leaves the project's earlier rows. Projects
/// least recently tried go first; a run stops before a project that would take it past
/// <see cref="ActiveDeploymentsJobSettings.MaxReadsPerRun"/> requests (the first project of a run is read whole) or once
/// <see cref="TimeShare"/> of the run time limit has passed. The item count is deployments kept.
/// </summary>
public sealed class ActiveDeploymentsJob(IOptions<CollectorOptions> options, TimeProvider time) : ICollectorJob
{
    public const string JobName = "activeDeployments";

    public const double TimeShare = 0.75;

    public const int RecordsPerEnvironment = 25;

    /// <summary>How recently an environment must have had a stored deployment to be read.</summary>
    public const int RecentDays = 30;

    /// <summary>How far back a waiting classic deployment's last change may be.</summary>
    public static readonly TimeSpan WaitingLookBack = TimeSpan.FromDays(1);

    /// <summary>Classic releases read per project, at most.</summary>
    public const int ReleasePageSize = 100;

    /// <summary>DeploymentOperationStatus values of a deployment queued but not started (Learn, api-version 7.0).</summary>
    public static readonly IReadOnlySet<string> WaitingStatuses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "queued", "scheduled", "pending", "approved", "deferred", "queuedForAgent", "queuedForPipeline", "evaluatingGates",
    };

    public string Name => JobName;

    public JobSettings Settings => options.Value.Jobs.ActiveDeployments;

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

    private sealed record ProjectPlan(string Project, bool HasReleases, IReadOnlyList<EnvironmentScan> Environments, ActiveDeploymentScan? Scan)
    {
        public int Cost => (HasReleases ? 2 : 0) + Environments.Count;
    }

    public async Task<int> RunAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var started = time.GetTimestamp();
        var allowed = TimeSpan.FromSeconds(options.Value.RunTimeoutSeconds * TimeShare);
        var cap = options.Value.Jobs.ActiveDeployments.MaxReadsPerRun;

        var plans = await PlanAsync(context, cancellationToken);
        var reads = 0;
        var kept = 0;
        var first = true;
        foreach (var plan in plans)
        {
            if (time.GetElapsedTime(started) >= allowed || (!first && reads + plan.Cost > cap))
            {
                break;
            }
            first = false;
            reads += plan.Cost;
            var scan = plan.Scan;
            if (scan is null)
            {
                scan = new ActiveDeploymentScan { ProfileId = context.Profile.Id, Collection = context.Collection, Project = plan.Project };
                context.Db.ActiveDeploymentScans.Add(scan);
            }
            scan.TriedAt = context.Now;
            List<ActiveDeployment>? found;
            try
            {
                found = await ReadAsync(context, plan, cancellationToken);
            }
            catch (AdoException)
            {
                // The project's earlier rows stay, with their older capture time.
                found = null;
            }
            if (found is not null)
            {
                // Removed and added in the one save below, so the project's rows always come from one read.
                context.Db.ActiveDeployments.RemoveRange(await context.Db.ActiveDeployments
                    .Where(row => row.ProfileId == context.Profile.Id && row.Collection == context.Collection && row.Project == plan.Project)
                    .ToListAsync(cancellationToken));
                context.Db.ActiveDeployments.AddRange(found);
                scan.ReadAt = context.Now;
                kept += found.Count;
            }
            await context.Db.SaveChangesAsync(cancellationToken);
        }
        return kept;
    }

    /// <summary>
    /// The projects to read, least recently tried first (never tried first of all): those with a classic release stage or
    /// a YAML environment deployed to lately, and those read before, whose rows a read with nothing to ask clears.
    /// </summary>
    private static async Task<List<ProjectPlan>> PlanAsync(CollectorJobContext context, CancellationToken cancellationToken)
    {
        var profileId = context.Profile.Id;
        var recent = context.Now.AddDays(-RecentDays);
        var environmentScans = await context.Db.EnvironmentScans.AsNoTracking()
            .Where(scan => scan.ProfileId == profileId && scan.Collection == context.Collection)
            .ToListAsync(cancellationToken);
        var deployed = (await context.Db.EnvironmentDeployments.AsNoTracking()
                .Where(deployment => deployment.ProfileId == profileId && deployment.Collection == context.Collection
                    && deployment.Kind == EnvironmentKinds.Yaml && deployment.FinishTime >= recent)
                .Select(deployment => new { deployment.Project, deployment.EnvironmentId })
                .Distinct()
                .ToListAsync(cancellationToken))
            .Select(deployment => (deployment.Project, deployment.EnvironmentId))
            .ToHashSet();
        var scans = await context.Db.ActiveDeploymentScans
            .Where(scan => scan.ProfileId == profileId && scan.Collection == context.Collection)
            .ToDictionaryAsync(scan => scan.Project, StringComparer.Ordinal, cancellationToken);

        var projects = environmentScans.Select(scan => scan.Project).Concat(scans.Keys).Distinct(StringComparer.Ordinal);
        return [.. projects
            .Select(project => new ProjectPlan(
                project,
                environmentScans.Any(scan => scan.Project == project && scan.Kind == EnvironmentKinds.Release),
                [.. environmentScans
                    .Where(scan => scan.Project == project && scan.Kind == EnvironmentKinds.Yaml && deployed.Contains((project, scan.EnvironmentId)))
                    .OrderBy(scan => scan.EnvironmentId)],
                scans.GetValueOrDefault(project)))
            .Where(plan => plan.Cost > 0 || plan.Scan is not null)
            .OrderBy(plan => plan.Scan is null ? 0 : 1)
            .ThenBy(plan => plan.Scan?.TriedAt ?? DateTimeOffset.MinValue)
            .ThenBy(plan => plan.Project, StringComparer.Ordinal)];
    }

    /// <summary>The project's unfinished deployments; throws <see cref="AdoException"/> when a read fails.</summary>
    private static async Task<List<ActiveDeployment>> ReadAsync(CollectorJobContext context, ProjectPlan plan, CancellationToken cancellationToken)
    {
        var rows = new List<ActiveDeployment>();
        if (plan.HasReleases)
        {
            var running = await GoneIsEmptyAsync(() => context.Client.GetActiveReleaseDeploymentsAsync(
                context.Collection, plan.Project, "inProgress", null, ReleasePageSize, cancellationToken));
            var notDeployed = await GoneIsEmptyAsync(() => context.Client.GetActiveReleaseDeploymentsAsync(
                context.Collection, plan.Project, "notDeployed", context.Now - WaitingLookBack, ReleasePageSize, cancellationToken));
            rows.AddRange(running
                .Where(deployment => deployment.CompletedOn is null && string.Equals(deployment.DeploymentStatus, "inProgress", StringComparison.OrdinalIgnoreCase))
                .Select(deployment => Release(context, plan.Project, deployment, ActiveDeploymentStates.InProgress)));
            rows.AddRange(notDeployed
                .Where(deployment => deployment.StartedOn is null && deployment.OperationStatus is { } status && WaitingStatuses.Contains(status))
                .Select(deployment => Release(context, plan.Project, deployment, ActiveDeploymentStates.Waiting)));
        }
        foreach (var environment in plan.Environments)
        {
            var records = await GoneIsEmptyAsync(() => context.Client.GetNewestDeploymentRecordsAsync(
                context.Collection, plan.Project, environment.EnvironmentId, RecordsPerEnvironment, cancellationToken));
            rows.AddRange(records
                .Where(record => record.FinishTime is null)
                .Select(record => new ActiveDeployment
                {
                    ProfileId = context.Profile.Id,
                    Collection = context.Collection,
                    Project = plan.Project,
                    Kind = EnvironmentKinds.Yaml,
                    EnvironmentId = environment.EnvironmentId,
                    Environment = environment.Environment,
                    RecordId = record.Id,
                    PipelineId = record.Definition?.Id,
                    Pipeline = Truncate(record.Definition?.Name ?? "", 256),
                    State = record.StartTime is null ? ActiveDeploymentStates.Waiting : ActiveDeploymentStates.InProgress,
                    QueueTime = record.QueueTime,
                    StartTime = record.StartTime,
                    CapturedAt = context.Now,
                }));
        }
        // A deployment listed twice (in both classic reads while it starts) is kept once.
        return [.. rows.DistinctBy(row => (row.Kind, row.EnvironmentId, row.RecordId))];
    }

    private static ActiveDeployment Release(CollectorJobContext context, string project, ReleaseDeploymentRecord deployment, string state) => new()
    {
        ProfileId = context.Profile.Id,
        Collection = context.Collection,
        Project = project,
        Kind = EnvironmentKinds.Release,
        EnvironmentId = deployment.DefinitionEnvironmentId,
        Environment = Truncate(deployment.ReleaseEnvironment?.Name ?? "", 256),
        RecordId = deployment.Id,
        PipelineId = deployment.ReleaseDefinition?.Id,
        Pipeline = Truncate(deployment.ReleaseDefinition?.Name ?? "", 256),
        ReleaseName = deployment.Release?.Name is { } name ? Truncate(name, 256) : null,
        State = state,
        OperationStatus = deployment.OperationStatus is { } status ? Truncate(status, 64) : null,
        QueueTime = deployment.QueuedOn,
        StartTime = state == ActiveDeploymentStates.InProgress ? deployment.StartedOn : null,
        CapturedAt = context.Now,
    };

    /// <summary>A read that is gone (404) or not permitted (403) has nothing unfinished; other errors propagate.</summary>
    private static async Task<IReadOnlyList<T>> GoneIsEmptyAsync<T>(Func<Task<IReadOnlyList<T>>> read)
    {
        try
        {
            return await read();
        }
        catch (AdoException error) when (error.Kind is AdoErrorKind.NotFound or AdoErrorKind.Forbidden)
        {
            return [];
        }
    }

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}
