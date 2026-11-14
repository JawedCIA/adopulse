namespace AdoPulse.MockAdo.Simulation;

/// <summary>Engine state for one agent. The REST shape (TaskAgent) is built from this in F-012.</summary>
public sealed record AgentState(
    int Id,
    string Name,
    string Version,
    bool Enabled,
    AgentStatus Status,
    DateTimeOffset CreatedOn,
    DateTimeOffset StatusChangedOn);
