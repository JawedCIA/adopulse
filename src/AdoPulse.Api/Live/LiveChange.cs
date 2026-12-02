namespace AdoPulse.Api.Live;

/// <summary>
/// Sent to a connection's group when one collector run finishes (F-026): which job, for which collection (null for a
/// server-wide job such as agents and queue, F-081),
/// and when. It carries no collected data; the browser refetches through the API, which checks its access.
/// </summary>
public sealed record LiveChange(Guid ConnectionId, string? Collection, string Job, DateTimeOffset FinishedAt);
