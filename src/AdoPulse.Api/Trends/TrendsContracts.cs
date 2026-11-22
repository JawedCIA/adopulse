using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Trends;

/// <summary>A pipeline seen in collected builds, and whether it is marked as a deployment.</summary>
public sealed record DeploymentPipelineItem(string Collection, string Project, int DefinitionId, string Name, bool Marked, DateTimeOffset? LastRun);

/// <summary>GET /api/admin/trends/deployment-pipelines (F-060): the version to send back with a change.</summary>
public sealed record DeploymentPipelinesResponse(Guid ConnectionId, string Version, IReadOnlyList<DeploymentPipelineItem> Pipelines);

public sealed record DeploymentPipelineRef(string? Collection, string? Project, int DefinitionId);

/// <summary>PUT /api/admin/trends/deployment-pipelines: the whole set of marked pipelines, and the version it was loaded at.</summary>
public sealed record DeploymentPipelinesRequest(string? Version, IReadOnlyList<DeploymentPipelineRef>? Pipelines);

/// <summary>
/// DORA figures for one window (F-060), over runs of the marked pipelines: successful deployments and finished runs
/// (canceled ones not counted), deployments per week, change failure rate (failed and partially succeeded runs over
/// finished runs), median time to restore in hours (from a failed run to the next successful run of the same
/// pipeline) and how many failures are not restored yet, and the median pull request cycle time in hours (creation
/// to completion; not lead time for changes). Rates and medians are null when there is nothing to measure.
/// </summary>
public sealed record DoraFigures(
    int Deployments, int FinishedRuns, double? DeploymentsPerWeek, double? ChangeFailureRate, double? TimeToRestoreHours, int NotRestored,
    double? PullRequestCycleTimeHours);

/// <summary>GET /api/insights/dora: status is ready, or notSetUp when no pipeline in scope is marked.</summary>
public sealed record DoraResponse(
    Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, string Window, string Status, DoraFigures Current, DoraFigures Previous,
    IReadOnlyList<string> Pipelines, IReadOnlyList<string> Projects);

/// <summary>One UTC week from Monday (<see cref="Start"/>, yyyy-MM-dd).</summary>
public sealed record TrendWeek(
    string Start, int Runs, double? RunSuccessRate, double? MedianRunMinutes, int Deployments, double? DeploymentFailureRate, double? TestPassRate,
    int PullRequestsOpened, int PullRequestsCompleted, double? PullRequestCycleTimeHours);

/// <summary>GET /api/insights/trends: the weeks, oldest first, and whether any pipeline in scope is marked as a deployment.</summary>
public sealed record TrendsResponse(
    Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<TrendWeek> Weeks, bool DeploymentsSetUp, IReadOnlyList<string> Projects);
