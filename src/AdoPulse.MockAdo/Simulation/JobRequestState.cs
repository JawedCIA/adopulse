namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A job request: queued (no AssignTime), running (AssignTime, no FinishTime), or finished.
/// <see cref="Duration"/> and <see cref="PlannedOutcome"/> are decided at queue time. Pools are the server's, so
/// <see cref="Collection"/> names the collection whose build the job runs (F-081).
/// </summary>
public sealed record JobRequestState(
    long RequestId,
    int PoolId,
    string Collection,
    Guid ProjectId,
    int DefinitionId,
    string DefinitionName,
    int BuildId,
    string BuildNumber,
    Guid PlanId,
    Guid JobId,
    DateTimeOffset QueueTime,
    TimeSpan Duration,
    JobOutcome PlannedOutcome,
    DateTimeOffset? AssignTime = null,
    DateTimeOffset? FinishTime = null,
    JobOutcome? Result = null,
    int? AgentId = null);
