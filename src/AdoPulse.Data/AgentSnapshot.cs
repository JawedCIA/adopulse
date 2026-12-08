namespace AdoPulse.Data;

/// <summary>
/// One agent as the collector saw it at <see cref="CapturedAt"/> (UTC). History for trends and the agents board.
/// Pools belong to the server, not a collection (F-081), so an agent is stored once per connection.
/// </summary>
public sealed class AgentSnapshot
{
    public long Id { get; set; }

    /// <summary>The connection profile this came from. A foreign key arrives with the profiles table (F-020).</summary>
    public Guid ProfileId { get; set; }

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

    /// <summary>The pipeline of the job the agent was running (assignedRequest.definition.name), when busy (F-030).</summary>
    public string? CurrentJobName { get; set; }

    /// <summary>The run of that job (assignedRequest.owner.name), for example a build number.</summary>
    public string? CurrentRunName { get; set; }

    /// <summary>When the agent got that job (assignedRequest.assignTime).</summary>
    public DateTimeOffset? CurrentJobStartedAt { get; set; }

    /// <summary>The result of the agent's last finished job (lastCompletedRequest.result), for example "failed".</summary>
    public string? LastJobResult { get; set; }

    public DateTimeOffset? LastJobFinishedAt { get; set; }

    /// <summary>When the agent's status last changed (statusChangedOn): for an offline agent, since when.</summary>
    public DateTimeOffset? StatusChangedAt { get; set; }

    /// <summary>The agent's osDescription as Azure DevOps reports it (F-098), at most 256 characters; null when absent.</summary>
    public string? OsDescription { get; set; }

    /// <summary>The agent's <c>Agent.OS</c> system capability (F-098), for example "Windows_NT"; null when absent.</summary>
    public string? AgentOs { get; set; }
}
