namespace AdoPulse.MockAdo.Simulation;

/// <summary>How a job ended. Maps to the TaskResult values succeeded, succeededWithIssues, failed, canceled, abandoned.</summary>
public enum JobOutcome
{
    Succeeded,
    SucceededWithIssues,
    Failed,
    Canceled,
    Abandoned,
}
