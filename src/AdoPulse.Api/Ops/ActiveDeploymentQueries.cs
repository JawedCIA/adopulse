using AdoPulse.Collector;
using AdoPulse.Collector.Jobs;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Ops;

/// <summary>
/// GET /api/ops/deployments/active (F-088): deployments not finished at each project's last read. ProjectsRead is how
/// many projects have been read, so "nothing deploying" can be told apart from "nothing read yet".
/// </summary>
public sealed record ActiveDeploymentsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    int ProjectsRead,
    int InProgress,
    int Waiting,
    IReadOnlyList<ActiveDeploymentRow> Deployments);

/// <summary>
/// A deployment in progress or waiting. Kind is yaml or release; Environment is the environment or, for a classic
/// release, the stage; OperationStatus is the DeploymentOperationStatus of a classic one (such as queuedForAgent).
/// </summary>
public sealed record ActiveDeploymentRow(
    string Collection, string Project, string Kind, string Environment, string Pipeline, string? ReleaseName, string State,
    string? OperationStatus, DateTimeOffset? QueueTime, DateTimeOffset? StartTime, DateTimeOffset CapturedAt);

/// <summary>Reads the active deployments snapshot (F-088) for the Environments page and the wall.</summary>
public sealed class ActiveDeploymentQueries(AdoPulseDbContext db, CollectorStatusQuery collector)
{
    public async Task<ActiveDeploymentsResponse> ActiveAsync(ConnectionProfile profile, IReadOnlyList<string> collections, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var statuses = (await collector.GetAsync(cancellationToken))
            .Where(status => status.ProfileId == profile.Id && status.Job == ActiveDeploymentsJob.JobName)
            .ToList();
        var freshness = collections
            .Select(collection => statuses.FirstOrDefault(status => status.Collection == collection))
            .Zip(collections, (status, collection) => new CollectionFreshness(collection, status?.LastSuccessAt, status?.State ?? "never"))
            .ToList();

        var projectsRead = await db.ActiveDeploymentScans.AsNoTracking()
            .CountAsync(scan => scan.ProfileId == profile.Id && collections.Contains(scan.Collection) && scan.ReadAt != null, cancellationToken);
        var rows = await db.ActiveDeployments.AsNoTracking()
            .Where(row => row.ProfileId == profile.Id && collections.Contains(row.Collection))
            .ToListAsync(cancellationToken);

        // In progress first, longest running first; then waiting, longest waiting first. Missing times go last.
        var ordered = rows
            .OrderBy(row => row.State == ActiveDeploymentStates.InProgress ? 0 : 1)
            .ThenBy(row => (row.State == ActiveDeploymentStates.InProgress ? row.StartTime : row.QueueTime) ?? DateTimeOffset.MaxValue)
            .ThenBy(row => row.Project, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.RecordId)
            .Select(row => new ActiveDeploymentRow(row.Collection, row.Project, row.Kind, row.Environment, row.Pipeline, row.ReleaseName, row.State,
                row.OperationStatus, row.QueueTime, row.StartTime, row.CapturedAt))
            .ToList();

        return new ActiveDeploymentsResponse(profile.Id, freshness, projectsRead,
            ordered.Count(row => row.State == ActiveDeploymentStates.InProgress), ordered.Count(row => row.State == ActiveDeploymentStates.Waiting), ordered);
    }
}
