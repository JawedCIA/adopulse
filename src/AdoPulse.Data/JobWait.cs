namespace AdoPulse.Data;

/// <summary>
/// How long one job request waited for an agent (F-031), recorded once, when it was assigned. Pools and their job
/// requests belong to the server (F-081), so the request id is unique per profile and pool.
/// </summary>
public sealed class JobWait
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public int PoolId { get; set; }

    public long RequestId { get; set; }

    public DateTimeOffset QueuedAt { get; set; }

    public DateTimeOffset AssignedAt { get; set; }

    public double WaitSeconds { get; set; }

    /// <summary>The agent that took the job (the request's reservedAgent, F-084); null when none was reserved or the wait was recorded before F-084.</summary>
    public int? AgentId { get; set; }

    public string? AgentName { get; set; }
}
