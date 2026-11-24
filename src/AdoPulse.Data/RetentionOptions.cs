namespace AdoPulse.Data;

/// <summary>How long stored history is kept (section Database:Retention).</summary>
public sealed class RetentionOptions
{
    public int AgentSnapshotDays { get; set; } = 90;

    public int CollectorRunDays { get; set; } = 30;

    /// <summary>Queue depth history (F-031).</summary>
    public int QueueSnapshotDays { get; set; } = 90;

    /// <summary>Job wait times (F-031).</summary>
    public int JobWaitDays { get; set; } = 90;

    /// <summary>Finished builds, for typical durations and failure history (F-032).</summary>
    public int CompletedBuildDays { get; set; } = 90;

    /// <summary>Running build snapshots and builds job captures (F-032).</summary>
    public int RunningBuildDays { get; set; } = 90;

    /// <summary>Automated test runs, for pass rates (F-042).</summary>
    public int TestRunDays { get; set; } = 90;

    /// <summary>Closed pull requests (F-043); open ones are kept while they stay open.</summary>
    public int PullRequestDays { get; set; } = 90;

    /// <summary>Deployments to environments (F-067).</summary>
    public int DeploymentDays { get; set; } = 90;

    /// <summary>Resolved alerts and their notifications (F-061); open ones are kept while open.</summary>
    public int AlertDays { get; set; } = 90;

    /// <summary>Recently attached files (F-041).</summary>
    public int AttachmentDays { get; set; } = 90;

    /// <summary>Who was active (F-050): personal data, so kept a short while by default.</summary>
    public int ActivityDays { get; set; } = 30;

    /// <summary>Per-minute request totals and platform checks (F-051).</summary>
    public int PlatformDays { get; set; } = 14;

    /// <summary>Rows deleted per statement, so a large purge never locks a table for long.</summary>
    public int BatchSize { get; set; } = 1000;
}
