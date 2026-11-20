namespace AdoPulse.Data;

/// <summary>
/// Where the pull requests job stands in one project (F-043): closed pull requests are kept from
/// <see cref="ClosedReadThrough"/> on (the first run's look-back), and when the project was last read.
/// </summary>
public sealed class PullRequestScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public DateTimeOffset ClosedReadThrough { get; set; }

    /// <summary>
    /// Where an unfinished read of older completed pull requests stopped (a <c>$skip</c>), so the next run continues
    /// the backlog; null when there is none.
    /// </summary>
    public int? CompletedBacklogSkip { get; set; }

    /// <summary>The same for abandoned pull requests.</summary>
    public int? AbandonedBacklogSkip { get; set; }

    /// <summary>When a run last read this project's open pull requests (null: not yet).</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
