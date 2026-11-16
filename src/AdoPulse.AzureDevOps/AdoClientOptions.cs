namespace AdoPulse.AzureDevOps;

/// <summary>Limits and resilience settings for one client. The defaults are the documented ones (docs/SECURITY.md).</summary>
public sealed class AdoClientOptions
{
    /// <summary>Each attempt of a request gives up after this long.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Larger responses are refused.</summary>
    public long MaxResponseBytes { get; init; } = 16L * 1024 * 1024;

    /// <summary>Attempts per request, the first included.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>The first wait between attempts; each later wait doubles it, scaled by jitter to 50-100%.</summary>
    public TimeSpan BaseDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>A Retry-After longer than this fails the request as rate limited instead of waiting.</summary>
    public TimeSpan MaxRetryAfter { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Consecutive failed requests that open the circuit.</summary>
    public int BreakerThreshold { get; init; } = 5;

    /// <summary>How long an open circuit fails requests without sending them.</summary>
    public TimeSpan BreakerOpenFor { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Paging stops with an error after this many pages.</summary>
    public int MaxPages { get; init; } = 1000;
}

/// <summary>Seams for tests: how the client waits between attempts and where jitter comes from.</summary>
public sealed class AdoClientHooks
{
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; init; }

    /// <summary>Returns a value from 0 to 1.</summary>
    public Func<double>? Jitter { get; init; }
}
