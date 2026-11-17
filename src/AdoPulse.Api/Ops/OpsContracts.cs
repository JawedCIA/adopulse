namespace AdoPulse.Api.Ops;

/// <summary>
/// Agent counts for one pool, from the latest agents snapshot. Idle means online, enabled, and not busy.
/// The baseline is the pool's most common agent version; DriftedAgents run another version (F-030).
/// </summary>
public sealed record PoolSummary(
    string Collection, int PoolId, string PoolName, int Total, int Online, int Offline, int Busy, int Idle, int Disabled,
    string? BaselineVersion, int DriftedAgents);

/// <summary>
/// How fresh one collection's agent data is: when it was captured and what the collector says. Its age is
/// worked out by the reader from <see cref="AsOf"/>, so the body (and its ETag) only changes with new data.
/// </summary>
public sealed record CollectionFreshness(string Collection, DateTimeOffset? AsOf, string CollectorState);

/// <summary>GET /api/ops/pools.</summary>
public sealed record PoolsResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PoolSummary> Pools);

/// <summary>
/// One agent as of the latest snapshot: its current job (pipeline, run, and start) when busy, its last
/// finished job, and when its status last changed (for an offline agent, since when).
/// </summary>
public sealed record AgentSummary(
    int Id,
    string Name,
    string Status,
    bool Enabled,
    bool Busy,
    string Version,
    DateTimeOffset CapturedAt,
    string? CurrentJobName,
    string? CurrentRunName,
    DateTimeOffset? CurrentJobStartedAt,
    string? LastJobResult,
    DateTimeOffset? LastJobFinishedAt,
    DateTimeOffset? StatusChangedAt,
    string? VersionDrift);

/// <summary>GET /api/ops/pools/{poolId}/agents.</summary>
public sealed record AgentsResponse(
    Guid ConnectionId, string Collection, int PoolId, DateTimeOffset? AsOf, string? BaselineVersion, IReadOnlyList<AgentSummary> Agents);

/// <summary>
/// One pool's queue from the latest queue snapshot (F-031): jobs waiting for an agent and jobs running.
/// LongestWaitSeconds is how long the oldest queued job had waited when the snapshot was taken; null
/// when nothing is queued.
/// </summary>
public sealed record PoolQueueSummary(
    string Collection, int PoolId, string PoolName, int Queued, int Running, DateTimeOffset? OldestQueuedAt, double? LongestWaitSeconds);

/// <summary>GET /api/ops/queue.</summary>
public sealed record QueueResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PoolQueueSummary> Pools);

/// <summary>
/// Jobs assigned to an agent in one time slice [Start, Start + slice), with the p50 and p95 of how long
/// they waited (nearest rank). Both are null when the slice has no jobs.
/// </summary>
public sealed record WaitSlice(DateTimeOffset Start, int Jobs, double? P50Seconds, double? P95Seconds);

/// <summary>
/// GET /api/ops/queue/waits: the slices of one range, oldest first, from From (inclusive) to To (exclusive),
/// with the totals over the whole range. PoolId is null for all pools.
/// </summary>
public sealed record WaitsResponse(
    Guid ConnectionId,
    string Range,
    int? PoolId,
    int SliceSeconds,
    DateTimeOffset From,
    DateTimeOffset To,
    int Jobs,
    double? P50Seconds,
    double? P95Seconds,
    IReadOnlyList<CollectionFreshness> Freshness,
    IReadOnlyList<WaitSlice> Slices);

/// <summary>
/// One agent of the latest snapshot with the pool it belongs to (F-036). Version drift is judged
/// against the agent's own pool's baseline.
/// </summary>
public sealed record PooledAgentSummary(
    string Collection,
    int PoolId,
    string PoolName,
    int Id,
    string Name,
    string Status,
    bool Enabled,
    bool Busy,
    string Version,
    DateTimeOffset CapturedAt,
    string? CurrentJobName,
    string? CurrentRunName,
    DateTimeOffset? CurrentJobStartedAt,
    string? LastJobResult,
    DateTimeOffset? LastJobFinishedAt,
    DateTimeOffset? StatusChangedAt,
    string? VersionDrift);

/// <summary>GET /api/ops/agents: every agent, sorted by pool name and then agent name.</summary>
public sealed record AllAgentsResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PooledAgentSummary> Agents);
