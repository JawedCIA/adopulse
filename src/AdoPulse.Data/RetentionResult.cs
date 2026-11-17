namespace AdoPulse.Data;

public sealed record RetentionResult(int AgentSnapshotsDeleted, int CollectorRunsDeleted, int QueueSnapshotsDeleted, int JobWaitsDeleted);
