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
}
