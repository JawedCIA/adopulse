namespace AdoPulse.Data;

public sealed record RetentionResult(int AgentSnapshotsDeleted, int CollectorRunsDeleted, int QueueSnapshotsDeleted, int JobWaitsDeleted,
    int CompletedBuildsDeleted, int RunningBuildsDeleted, int BuildsCapturesDeleted, int TestRunsDeleted, int PullRequestsDeleted, int AttachmentsDeleted,
    int PlatformMinutesDeleted, int PlatformChecksDeleted, int ActivitiesDeleted, int DeploymentsDeleted, int AlertsDeleted,
    int AgentHoursDeleted, int TaskUsagesDeleted, int TaskUsageReadsDeleted,
    int ActiveDeploymentsDeleted, int ActiveDeploymentScansDeleted);
