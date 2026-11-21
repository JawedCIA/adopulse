namespace AdoPulse.Data;

/// <summary>
/// A project the platform job last saw in a state other than wellFormed (F-051): new, createPending, or deleting
/// (Projects - List stateFilter). The list for a collection is replaced on each run.
/// </summary>
public sealed class PendingProject
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string ProjectId { get; set; }

    public required string Name { get; set; }

    public required string State { get; set; }

    /// <summary>The project's lastUpdateTime, when the server sends it.</summary>
    public DateTimeOffset? LastUpdateTime { get; set; }

    /// <summary>When the platform job last saw it in this state.</summary>
    public DateTimeOffset SeenAt { get; set; }
}
