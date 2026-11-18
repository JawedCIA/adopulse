namespace AdoPulse.Data;

/// <summary>
/// A finished build (F-032), recorded once, for typical durations and failure history. Who requested
/// the build is deliberately not stored.
/// </summary>
public sealed class CompletedBuild
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string ProjectName { get; set; }

    /// <summary>Unique per profile and collection.</summary>
    public int BuildId { get; set; }

    public int DefinitionId { get; set; }

    public required string DefinitionName { get; set; }

    public required string BuildNumber { get; set; }

    public DateTimeOffset? QueueTime { get; set; }

    public DateTimeOffset? StartTime { get; set; }

    public DateTimeOffset FinishTime { get; set; }

    /// <summary>BuildResult: succeeded, partiallySucceeded, failed, canceled.</summary>
    public required string Result { get; set; }
}
