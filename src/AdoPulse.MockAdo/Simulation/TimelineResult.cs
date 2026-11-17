namespace AdoPulse.MockAdo.Simulation;

/// <summary>TaskResult values a timeline record can end with.</summary>
public enum TimelineResult
{
    Succeeded,
    SucceededWithIssues,
    Failed,
    Canceled,
    Skipped,
    Abandoned,
}
