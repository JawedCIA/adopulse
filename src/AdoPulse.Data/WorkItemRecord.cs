namespace AdoPulse.Data;

/// <summary>
/// One work item as last seen by the work items job (F-040): only what the counts need. No title, no
/// people. Unique per profile and collection, whatever its project (an item moved between projects moves
/// its row).
/// </summary>
public sealed class WorkItemRecord
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    /// <summary>The work item's id in Azure DevOps.</summary>
    public int ItemId { get; set; }

    public required string Project { get; set; }

    public required string Type { get; set; }

    public required string State { get; set; }

    public DateTimeOffset ChangedDate { get; set; }

    /// <summary>The full pass that last saw the item; once a pass completes, items it did not see are dropped.</summary>
    public Guid SeenInPass { get; set; }
}
