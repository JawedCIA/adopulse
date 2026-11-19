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

    /// <summary>The failure details were read from the timeline (F-033).</summary>
    public const string DetailsRead = "read";

    /// <summary>The timeline could not be read (gone or not permitted); the build is still a failure.</summary>
    public const string DetailsUnavailable = "unavailable";

    /// <summary>
    /// For a failed build (F-033): null until the builds job reads its timeline, then <see cref="DetailsRead"/>
    /// or <see cref="DetailsUnavailable"/>. Always null for other results.
    /// </summary>
    public string? FailureDetails { get; set; }

    /// <summary>The Stage above the first failed task, by name.</summary>
    public string? FailedStage { get; set; }

    /// <summary>The Job above the first failed task, by name.</summary>
    public string? FailedJob { get; set; }

    /// <summary>The first failed task, by name.</summary>
    public string? FailedTask { get; set; }

    /// <summary>The first error message of the failed task (or its job), at most 500 characters.</summary>
    public string? FailureMessage { get; set; }
}
