namespace AdoPulse.Data;

/// <summary>One agent as the collector saw it at <see cref="CapturedAt"/> (UTC). History for trends and the agents board.</summary>
public sealed class AgentSnapshot
{
    public long Id { get; set; }

    /// <summary>The connection profile this came from. A foreign key arrives with the profiles table (F-020).</summary>
    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public int PoolId { get; set; }

    public required string PoolName { get; set; }

    public int AgentId { get; set; }

    public required string AgentName { get; set; }

    /// <summary>"online" or "offline", as Azure DevOps reports it.</summary>
    public required string Status { get; set; }

    public bool Enabled { get; set; }

    /// <summary>The agent had an assigned job request when captured.</summary>
    public bool Busy { get; set; }

    public required string Version { get; set; }

    public DateTimeOffset CapturedAt { get; set; }
}
