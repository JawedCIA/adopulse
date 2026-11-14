namespace AdoPulse.MockAdo.Simulation;

/// <summary>Engine state for one agent. The REST shape (TaskAgent) is built from this.</summary>
public sealed record AgentState(
    int Id,
    string Name,
    string Version,
    string OsDescription,
    bool Enabled,
    AgentStatus Status,
    DateTimeOffset CreatedOn,
    DateTimeOffset StatusChangedOn,
    long? AssignedRequestId = null,
    JobRequestState? LastCompletedRequest = null,
    DateTimeOffset? OfflineUntil = null,
    DateTimeOffset? DisabledUntil = null);
