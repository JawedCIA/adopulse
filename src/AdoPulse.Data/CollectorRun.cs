namespace AdoPulse.Data;

/// <summary>One run of a collector job, for freshness and lag (F-023, F-034).</summary>
public sealed class CollectorRun
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Job { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public int ItemCount { get; set; }

    /// <summary>A short, sanitized error summary. Never a secret, stack trace, or raw response.</summary>
    public string? Error { get; set; }

    /// <summary>
    /// How the run ended: <see cref="Succeeded"/>, <see cref="Failed"/>, <see cref="Stopped"/> (the
    /// collector shut down mid-run), or <see cref="Skipped"/> (the job does not apply, with the reason in
    /// <see cref="Error"/>). Null while the run is still going.
    /// </summary>
    public string? Outcome { get; set; }

    /// <summary>The collection a server-wide job's runs are recorded under (F-081): they read through every collection.</summary>
    public const string AllCollections = "";

    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Stopped = "stopped";
    public const string Skipped = "skipped";
}
