namespace AdoPulse.Api.Ops;

// GET /api/ops/overview (F-037). A stage's Status is ready (data collected), notCollected (none yet), or
// notAvailable (its collector job is skipped for this account); AsOf is when its data was captured.

public sealed record OverviewQueueStage(string Status, DateTimeOffset? AsOf, int Queued, double? P95WaitSeconds);

public sealed record OverviewAgents(string Status, DateTimeOffset? AsOf, int Online, int Busy, int Idle, int Offline);

public sealed record OverviewRunning(string Status, DateTimeOffset? AsOf, int Running);

/// <summary>Finished runs (canceled left out); a failure is failed or partiallySucceeded.</summary>
public sealed record OverviewResults(
    string Status, DateTimeOffset? AsOf, int SucceededLastHour, int FailedLastHour, int Finished24h, int Failed24h, double? SuccessRate24h);

/// <summary>A health check: ok, warning, or unknown (no data), the measured value, and why when it is not ok.</summary>
public sealed record OverviewCheck(string Id, string Label, string Status, string Value, string? Reason);

/// <summary>The server's status from the platform checks (up, degraded, down, or unknown).</summary>
public sealed record OverviewPlatform(string Status, DateTimeOffset? AsOf);

public sealed record OverviewCount(int? Value, DateTimeOffset? AsOf);

/// <summary>The change failure rate over 30 days, when deployment pipelines are marked (<see cref="SetUp"/>).</summary>
public sealed record OverviewRate(bool SetUp, double? Rate, DateTimeOffset? AsOf);

/// <summary>
/// The Overview: the flow Queue, Agents, Running, Results; health checks; and the System layer chips.
/// <see cref="Freshness"/> has one entry per collection: the oldest capture and the worst state of the agents, queue,
/// and builds jobs.
/// </summary>
public sealed record OverviewResponse(
    Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, OverviewQueueStage Queue, OverviewAgents Agents, OverviewRunning Running,
    OverviewResults Results, IReadOnlyList<OverviewCheck> Checks, OverviewPlatform Platform, OverviewCount ProductionDeployments,
    OverviewRate ChangeFailureRate, OverviewCount OpenPullRequests);
