namespace AdoPulse.Data;

/// <summary>
/// A work item state's category (F-040), from Work Item Type States - List: Proposed, InProgress, Resolved,
/// Completed, Removed, or any other value the server sends. One per profile, collection, project, type, and state.
/// </summary>
public sealed class WorkItemStateCategory
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public required string Type { get; set; }

    public required string State { get; set; }

    public required string Category { get; set; }
}
