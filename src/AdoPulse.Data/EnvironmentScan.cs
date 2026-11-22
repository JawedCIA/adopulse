namespace AdoPulse.Data;

/// <summary>
/// An environment the environments job found (F-067), and where it stands there: whether older records are still to be
/// read, and when it last saw and read the environment.
/// </summary>
public sealed class EnvironmentScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary><see cref="EnvironmentKinds.Yaml"/> or <see cref="EnvironmentKinds.Release"/> (a classic release stage).</summary>
    public string Kind { get; set; } = EnvironmentKinds.Yaml;

    public int EnvironmentId { get; set; }

    public required string Environment { get; set; }

    /// <summary>A classic stage's place in its release pipeline (rank); null for YAML environments, which have no order.</summary>
    public int? Rank { get; set; }

    /// <summary>The release pipeline a classic stage belongs to.</summary>
    public int? ReleasePipelineId { get; set; }

    public string? ReleasePipeline { get; set; }

    /// <summary>
    /// True until a read reaches the end of the look-back (or of the records): while true, a run reads on past records
    /// it already has, so a read cut short by the cap or the time limit is finished later.
    /// </summary>
    public bool BacklogOpen { get; set; } = true;

    /// <summary>When a run last read this environment's records in full (null: not yet).</summary>
    public DateTimeOffset? ReadAt { get; set; }

    /// <summary>When a run last saw this environment in the project's list; one not seen for a while has gone.</summary>
    public DateTimeOffset? SeenAt { get; set; }
}
