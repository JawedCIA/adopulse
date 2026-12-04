namespace AdoPulse.Data;

/// <summary>
/// One task a pipeline uses (F-085): a task (by id, name, and version) seen in the timeline of the pipeline's latest
/// completed run that was read. A pipeline's rows all come from the same run and are replaced together, never mixed.
/// The same task at two versions in one pipeline is two rows; a task used by several steps of one run is one row.
/// </summary>
public sealed class TaskUsage
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary>The pipeline (build definition).</summary>
    public int DefinitionId { get; set; }

    /// <summary>The pipeline's name as stored with the run read, at most 256 characters.</summary>
    public required string DefinitionName { get; set; }

    /// <summary>The task definition's id (TaskReference.id).</summary>
    public Guid TaskId { get; set; }

    /// <summary>The task's name (TaskReference.name), at most 256 characters.</summary>
    public required string TaskName { get; set; }

    /// <summary>The task's version (TaskReference.version), such as 2.247.1, at most 64 characters.</summary>
    public required string TaskVersion { get; set; }

    /// <summary>The run whose timeline was read.</summary>
    public int BuildId { get; set; }

    public required string BuildNumber { get; set; }

    /// <summary>When the run read finished; the rows go with the run under the completed-build retention.</summary>
    public DateTimeOffset FinishTime { get; set; }
}
