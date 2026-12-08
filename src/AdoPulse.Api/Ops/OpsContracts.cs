namespace AdoPulse.Api.Ops;

/// <summary>
/// Agent counts for one pool, from the latest agents snapshot. Idle means online, enabled, and not busy.
/// The baseline is the pool's most common agent version; DriftedAgents run another version (F-030).
/// Pools belong to the server, not a collection (F-081), so a pool is listed once per connection.
/// </summary>
public sealed record PoolSummary(
    int PoolId, string PoolName, int Total, int Online, int Offline, int Busy, int Idle, int Disabled,
    string? BaselineVersion, int DriftedAgents);

/// <summary>
/// How fresh one collection's data is: when it was captured and what the collector says. Its age is
/// worked out by the reader from <see cref="AsOf"/>, so the body (and its ETag) only changes with new data.
/// Collection is null for server-wide data read through all of a connection's collections: agent pools, their
/// agents, and their queue (F-081).
/// </summary>
public sealed record CollectionFreshness(string? Collection, DateTimeOffset? AsOf, string CollectorState);

/// <summary>GET /api/ops/pools.</summary>
public sealed record PoolsResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PoolSummary> Pools);

/// <summary>
/// One agent as of the latest snapshot: its current job (pipeline, run, and start) when busy, its last
/// finished job, and when its status last changed (for an offline agent, since when). <c>Os</c> is the operating
/// system family (F-098): windows, linux, macos, or other; <c>OsDescription</c> is the agent's own text, or null.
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
    string? VersionDrift,
    string Os,
    string? OsDescription);

/// <summary>GET /api/ops/pools/{poolId}/agents.</summary>
public sealed record AgentsResponse(
    Guid ConnectionId, int PoolId, DateTimeOffset? AsOf, string? BaselineVersion, IReadOnlyList<AgentSummary> Agents);

/// <summary>
/// One pool's queue from the latest queue snapshot (F-031): jobs waiting for an agent and jobs running.
/// LongestWaitSeconds is how long the oldest queued job had waited when the snapshot was taken; null
/// when nothing is queued.
/// </summary>
public sealed record PoolQueueSummary(
    int PoolId, string PoolName, int Queued, int Running, DateTimeOffset? OldestQueuedAt, double? LongestWaitSeconds);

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
/// against the agent's own pool's baseline. <c>Os</c> and <c>OsDescription</c> as in <see cref="AgentSummary"/> (F-098).
/// </summary>
public sealed record PooledAgentSummary(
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
    string? VersionDrift,
    string Os,
    string? OsDescription);

/// <summary>GET /api/ops/agents: every agent, sorted by pool name and then agent name.</summary>
public sealed record AllAgentsResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PooledAgentSummary> Agents);

/// <summary>One stage of a running pipeline: TimelineRecordState and, once completed, TaskResult.</summary>
public sealed record PipelineStage(string Name, int Order, string State, string? Result);

/// <summary>
/// A pipeline run in progress at the latest capture (F-032). ElapsedSeconds is measured to the capture
/// time; TypicalSeconds is the median duration of the pipeline's last 20 succeeded runs (none with
/// fewer than 3); Stuck means elapsed is more than twice the typical duration. Url opens the run in
/// Azure DevOps.
/// </summary>
public sealed record RunningPipeline(
    string Collection,
    string Project,
    int DefinitionId,
    string PipelineName,
    int BuildId,
    string BuildNumber,
    DateTimeOffset? StartTime,
    double? ElapsedSeconds,
    double? TypicalSeconds,
    bool Stuck,
    string Url,
    IReadOnlyList<PipelineStage> Stages);

/// <summary>GET /api/ops/runs/running: runs longest-running first, and every project seen, for the filter.</summary>
public sealed record RunningPipelinesResponse(
    Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<string> Projects, IReadOnlyList<RunningPipeline> Runs);

/// <summary>A failed run (F-033): where it failed, when known, and a link to it in Azure DevOps.</summary>
/// <param name="Details">pending (not read yet), read, or unavailable (the timeline could not be read).</param>
public sealed record FailedRun(
    string Collection,
    string Project,
    int DefinitionId,
    string PipelineName,
    int BuildId,
    string BuildNumber,
    DateTimeOffset FinishTime,
    double? DurationSeconds,
    string Details,
    string? FailedStage,
    string? FailedJob,
    string? FailedTask,
    string? Message,
    string Url);

/// <summary>A pipeline's failed and completed runs in the window.</summary>
public sealed record FailingPipeline(string Collection, string Project, int DefinitionId, string PipelineName, int Failed, int Completed);

/// <summary>A task and how many failed runs stopped at it in the window.</summary>
public sealed record FailingTask(string Task, int Failed);

/// <summary>The window's failed runs out of every completed run (null rate when none completed), and the most failing.</summary>
public sealed record FailureSummary(int Failed, int Completed, double? FailureRate, IReadOnlyList<FailingPipeline> TopPipelines, IReadOnlyList<FailingTask> TopTasks);

/// <summary>A pipeline offered by the filter.</summary>
public sealed record PipelineChoice(string Project, int DefinitionId, string PipelineName);

/// <summary>GET /api/ops/runs/failed.</summary>
public sealed record FailedRunsResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    FailureSummary Summary,
    IReadOnlyList<FailedRun> Runs,
    string? NextCursor,
    IReadOnlyList<string> Projects,
    IReadOnlyList<PipelineChoice> Pipelines);
