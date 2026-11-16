namespace AdoPulse.Api.Ops;

/// <summary>Agent counts for one pool, from the latest agents snapshot. Idle means online, enabled, and not busy.</summary>
public sealed record PoolSummary(
    string Collection, int PoolId, string PoolName, int Total, int Online, int Offline, int Busy, int Idle, int Disabled);

/// <summary>
/// How fresh one collection's agent data is: when it was captured and what the collector says. Its age is
/// worked out by the reader from <see cref="AsOf"/>, so the body (and its ETag) only changes with new data.
/// </summary>
public sealed record CollectionFreshness(string Collection, DateTimeOffset? AsOf, string CollectorState);

/// <summary>GET /api/ops/pools.</summary>
public sealed record PoolsResponse(Guid ConnectionId, IReadOnlyList<CollectionFreshness> Freshness, IReadOnlyList<PoolSummary> Pools);

/// <summary>One agent as of the latest snapshot.</summary>
public sealed record AgentSummary(int Id, string Name, string Status, bool Enabled, bool Busy, string Version, DateTimeOffset CapturedAt);

/// <summary>GET /api/ops/pools/{poolId}/agents.</summary>
public sealed record AgentsResponse(Guid ConnectionId, string Collection, int PoolId, DateTimeOffset? AsOf, IReadOnlyList<AgentSummary> Agents);
