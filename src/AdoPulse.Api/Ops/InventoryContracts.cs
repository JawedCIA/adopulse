namespace AdoPulse.Api.Ops;

/// <summary>
/// One inventory figure (F-076). Status: <c>ready</c>, <c>notCollected</c> (its job has not run yet),
/// <c>notPermitted</c> (the connection's account may not read that area), or <c>notAvailable</c> (the server does
/// not offer it). <paramref name="AsOf"/> is the oldest of its collections' latest successful runs.
/// <paramref name="Since"/>, for a figure over a window, is when the stored data starts, if that is inside the
/// window: "30 days" then covers only since that time.
/// </summary>
public sealed record InventoryFigure(string Status, DateTimeOffset? AsOf, long? Value, DateTimeOffset? Since);

/// <summary>The counts that belong to one collection, and add up across collections.</summary>
public sealed record InventoryCollectionCounts(
    InventoryFigure TeamProjects,
    InventoryFigure ActiveTeamProjects,
    InventoryFigure BuildPipelines,
    InventoryFigure ReleasePipelines,
    InventoryFigure Repositories,
    InventoryFigure WorkItems,
    InventoryFigure TestCases,
    InventoryFigure PipelineRuns30d,
    InventoryFigure PullRequestsMerged30d,
    InventoryFigure TestRuns30d,
    double? TestPassRate30d,
    InventoryFigure ActiveUsers30d,
    InventoryFigure Deployments30d);

/// <summary>
/// The whole server: every collection's counts added up (people counted once), plus the agent pools, which on
/// Azure DevOps Server belong to the server, so each pool and agent counts once however many collections show it.
/// </summary>
public sealed record InventoryTotals(
    InventoryFigure TeamProjects,
    InventoryFigure ActiveTeamProjects,
    InventoryFigure Pools,
    InventoryFigure Agents,
    InventoryFigure AgentsOnline,
    InventoryFigure BuildPipelines,
    InventoryFigure ReleasePipelines,
    InventoryFigure Repositories,
    InventoryFigure WorkItems,
    InventoryFigure TestCases,
    InventoryFigure PipelineRuns30d,
    InventoryFigure PullRequestsMerged30d,
    InventoryFigure TestRuns30d,
    double? TestPassRate30d,
    InventoryFigure ActiveUsers30d,
    InventoryFigure Deployments30d);

public sealed record InventoryCollectionRow(string Collection, bool Answering, InventoryCollectionCounts Counts);

/// <summary>GET /api/ops/overview/inventory: the platform inventory for the Overview's band (F-076).</summary>
public sealed record InventoryResponse(
    Guid ConnectionId,
    int Collections,
    int CollectionsAnswering,
    int ActiveCommitThreshold,
    InventoryTotals Totals,
    IReadOnlyList<InventoryCollectionRow> ByCollection);
