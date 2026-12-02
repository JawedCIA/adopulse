namespace AdoPulse.Data;

/// <summary>
/// One pool's queue at one moment (F-031): jobs waiting for an agent and jobs running. Pools belong to the server,
/// so a pool's queue is stored once per connection (F-081).
/// </summary>
public sealed class QueueSnapshot
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public int PoolId { get; set; }

    public required string PoolName { get; set; }

    /// <summary>Job requests not yet assigned to an agent.</summary>
    public int Queued { get; set; }

    /// <summary>Job requests assigned and not finished.</summary>
    public int Running { get; set; }

    /// <summary>When the longest-waiting queued job was queued; null when nothing is queued.</summary>
    public DateTimeOffset? OldestQueuedAt { get; set; }

    public DateTimeOffset CapturedAt { get; set; }
}
