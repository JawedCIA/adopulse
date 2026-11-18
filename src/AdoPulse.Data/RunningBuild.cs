namespace AdoPulse.Data;

/// <summary>
/// A build in progress at one capture (F-032), with its stages in timeline order. Every build of a
/// run is written with the run's capture time, so one capture is one consistent picture.
/// </summary>
public sealed class RunningBuild
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string ProjectName { get; set; }

    public int BuildId { get; set; }

    public int DefinitionId { get; set; }

    public required string DefinitionName { get; set; }

    public required string BuildNumber { get; set; }

    public DateTimeOffset? StartTime { get; set; }

    public DateTimeOffset CapturedAt { get; set; }

    public List<RunningStage> Stages { get; set; } = [];
}

/// <summary>One stage of a running build: TimelineRecordState and, once completed, TaskResult.</summary>
public sealed class RunningStage
{
    public required string Name { get; set; }

    public int Order { get; set; }

    public required string State { get; set; }

    public string? Result { get; set; }
}
