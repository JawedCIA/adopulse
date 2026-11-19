namespace AdoPulse.Data;

/// <summary>
/// Where the work items job stands in one project (F-040): the current full pass (its id, start, the last
/// work item id reached, and items seen so far), when a pass last completed, and from when changed items are
/// read between passes. A pass is spread over as many runs as it needs.
/// </summary>
public sealed class WorkItemScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary>The pass in progress, or the last one when none is.</summary>
    public Guid PassId { get; set; }

    public DateTimeOffset PassStartedAt { get; set; }

    /// <summary>The highest work item id the pass has reached; the next run continues after it.</summary>
    public int PassPosition { get; set; }

    /// <summary>Work items the current pass has seen so far.</summary>
    public int PassScanned { get; set; }

    /// <summary>True once any full pass of this project has completed: until then the counts are partial.</summary>
    public bool FirstPassCompleted { get; set; }

    public DateTimeOffset? LastPassCompletedAt { get; set; }

    /// <summary>Changed items are read from this time on, between passes.</summary>
    public DateTimeOffset? ChangedSince { get; set; }

    /// <summary>
    /// Where the project's counts come from (F-044): <c>wiql</c> (the scan, per-item rows) or <c>analytics</c>
    /// (one aggregated OData query, no per-item rows).
    /// </summary>
    public string Source { get; set; } = "wiql";
}
