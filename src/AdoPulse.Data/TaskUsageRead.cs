namespace AdoPulse.Data;

/// <summary>
/// The run of a pipeline the task usage job last read (F-085), one per pipeline. A timeline that was gone or not
/// permitted still counts as read, so the job moves on and keeps the pipeline's earlier <see cref="TaskUsage"/> rows.
/// </summary>
public sealed class TaskUsageRead
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public int DefinitionId { get; set; }

    /// <summary>The run last read.</summary>
    public int BuildId { get; set; }

    /// <summary>When that run finished.</summary>
    public DateTimeOffset FinishTime { get; set; }

    /// <summary>When the job read it; a pipeline is read again at most every MinHoursBetweenReads.</summary>
    public DateTimeOffset ReadAt { get; set; }
}
