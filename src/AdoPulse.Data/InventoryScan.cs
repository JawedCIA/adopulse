namespace AdoPulse.Data;

/// <summary>
/// Where the inventory job (F-076) stands in a collection: a full pass reads every project at most once a day, can stop
/// at its time budget and resume, and only at its end drops projects it no longer saw.
/// </summary>
public sealed class InventoryScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    /// <summary>When the pass under way began; null between passes.</summary>
    public DateTimeOffset? PassStartedAt { get; set; }

    /// <summary>The name of the last project read in the pass under way (projects are read in name order).</summary>
    public string? LastProject { get; set; }

    /// <summary>When the last full pass ended; null before the first.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
}
