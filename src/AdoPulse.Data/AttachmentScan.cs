namespace AdoPulse.Data;

/// <summary>
/// Where the attachments job stands in one project (F-041): work items changed from <see cref="ChangedSince"/> on
/// are read next, and when a run last read the project through.
/// </summary>
public sealed class AttachmentScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public DateTimeOffset ChangedSince { get; set; }

    /// <summary>The highest work item id an unfinished read reached; the next run continues after it (0: none).</summary>
    public int Position { get; set; }

    /// <summary>When a run last read this project through to its own time (null: not yet).</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
