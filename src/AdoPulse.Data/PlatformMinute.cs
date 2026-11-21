namespace AdoPulse.Data;

/// <summary>
/// One minute of requests AdoPulse sent to one connection's API area (F-051): how many ended each way, their
/// total and longest duration, and how many fell in each latency bucket. Nothing else about the requests is kept.
/// </summary>
public sealed class PlatformMinute
{
    /// <summary>Upper bounds of the latency buckets in milliseconds; a last bucket holds anything longer.</summary>
    public static readonly IReadOnlyList<int> LatencyBoundsMilliseconds = [50, 100, 250, 500, 1000, 2000, 5000, 10_000];

    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    /// <summary>The start of the minute, UTC.</summary>
    public DateTimeOffset Minute { get; set; }

    /// <summary>core, distributedtask, build, wit, test, git, analytics, or other.</summary>
    public required string Area { get; set; }

    public int Successes { get; set; }

    public int ClientErrors { get; set; }

    public int Throttled { get; set; }

    public int ServerErrors { get; set; }

    public int Timeouts { get; set; }

    public int NetworkErrors { get; set; }

    /// <summary>Requests not sent because the circuit breaker was open; they have no duration.</summary>
    public int CircuitOpen { get; set; }

    /// <summary>Total duration of the requests that were sent.</summary>
    public long TotalMilliseconds { get; set; }

    public long MaxMilliseconds { get; set; }

    /// <summary>Requests sent per latency bucket: one per bound in <see cref="LatencyBoundsMilliseconds"/>, then one for longer.</summary>
    public int[] Latency { get; set; } = new int[LatencyBoundsMilliseconds.Count + 1];

    /// <summary>Requests that were sent (all but those the open circuit refused).</summary>
    public int Sent => Successes + ClientErrors + Throttled + ServerErrors + Timeouts + NetworkErrors;
}
