namespace AdoPulse.MockAdo.Simulation;

/// <summary>
/// A build. Every build has exactly one agent job, so a build is the build-side view of its job request:
/// same build id, number, definition, project, plan, and times. Not started (no <see cref="StartTime"/>),
/// in progress (no <see cref="FinishTime"/>), or completed. <see cref="Duration"/> and
/// <see cref="PlannedOutcome"/> are decided at queue time; <see cref="Outcome"/> is how it really ended.
/// </summary>
public sealed record BuildState(
    int Id,
    string BuildNumber,
    Guid ProjectId,
    int DefinitionId,
    string DefinitionName,
    int PoolId,
    Guid PlanId,
    Guid JobId,
    DateTimeOffset QueueTime,
    TimeSpan Duration,
    JobOutcome PlannedOutcome,
    DateTimeOffset? StartTime = null,
    DateTimeOffset? FinishTime = null,
    JobOutcome? Outcome = null,
    string? AgentName = null)
{
    public BuildStatus Status =>
        FinishTime is not null ? BuildStatus.Completed
        : StartTime is not null ? BuildStatus.InProgress
        : BuildStatus.NotStarted;

    /// <summary>The build as its job request in <paramref name="pool"/> shows it right now.</summary>
    public static BuildState FromJob(JobRequestState job, PoolState pool)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(pool);

        var agentName = job.AgentId is int agentId
            ? pool.Agents.FirstOrDefault(agent => agent.Id == agentId)?.Name
            : null;
        return new BuildState(job.BuildId, job.BuildNumber, job.ProjectId, job.DefinitionId, job.DefinitionName,
            job.PoolId, job.PlanId, job.JobId, job.QueueTime, job.Duration, job.PlannedOutcome,
            job.AssignTime, job.FinishTime, job.Result, agentName);
    }
}
