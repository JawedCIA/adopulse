using AdoPulse.Api.Ops;

namespace AdoPulse.Api.Platform;

/// <summary>
/// Requests AdoPulse sent: how many, how many failed on the server's side (5xx, timeouts, network errors; a 4xx
/// means the server answered, so it does not count), the share that failed, how many were throttled or refused by
/// the open circuit, and response-time percentiles estimated from the latency buckets (null with no requests).
/// </summary>
public sealed record PlatformTotals(
    int Requests, int Errors, double ErrorRate, int Throttled, int CircuitOpen, int? P50Ms, int? P95Ms, long? MaxMs);

/// <summary>The same for one API area: core, distributedtask, build, wit, test, git, analytics, or other.</summary>
public sealed record PlatformAreaHealth(
    string Area, int Requests, int Errors, double ErrorRate, int Throttled, int CircuitOpen, int? P50Ms, int? P95Ms, long? MaxMs);

/// <summary>One bucket of the timeline (5 minutes, or an hour for 7d), from <see cref="Start"/>.</summary>
public sealed record PlatformPoint(DateTimeOffset Start, int Requests, int Errors, int? P50Ms, int? P95Ms, double? Availability);

/// <summary>A project in new, createPending, or deleting whose last update was more than 30 minutes ago.</summary>
public sealed record StuckProject(string Collection, string Name, string State, DateTimeOffset LastUpdateTime);

/// <summary>An area from the last Test connection.</summary>
public sealed record PlatformProbeArea(string Area, string Status);

/// <summary>
/// GET /api/platform/health (F-051). <see cref="Status"/> is up, degraded, down, or unknown (no checks yet), with
/// the reasons; <see cref="Breaker"/> is closed, open, or unknown; <see cref="Availability"/> is the share of
/// platform checks in the window that succeeded.
/// </summary>
public sealed record PlatformHealthResponse(
    Guid ConnectionId,
    IReadOnlyList<CollectionFreshness> Freshness,
    string Window,
    string Status,
    IReadOnlyList<string> Reasons,
    double? Availability,
    int Checks,
    int FailedChecks,
    DateTimeOffset? LastContact,
    string Breaker,
    PlatformTotals Overall,
    IReadOnlyList<PlatformAreaHealth> Areas,
    IReadOnlyList<PlatformPoint> Timeline,
    IReadOnlyList<StuckProject> StuckProjects,
    DateTimeOffset? ProbedAt,
    IReadOnlyList<PlatformProbeArea> ProbeAreas);
