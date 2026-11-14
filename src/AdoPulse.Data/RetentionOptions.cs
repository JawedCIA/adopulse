namespace AdoPulse.Data;

/// <summary>How long stored history is kept (section Database:Retention).</summary>
public sealed class RetentionOptions
{
    public int AgentSnapshotDays { get; set; } = 90;

    public int CollectorRunDays { get; set; } = 30;

    /// <summary>Rows deleted per statement, so a large purge never locks a table for long.</summary>
    public int BatchSize { get; set; } = 1000;
}
