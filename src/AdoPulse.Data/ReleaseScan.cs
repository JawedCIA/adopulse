namespace AdoPulse.Data;

/// <summary>
/// Where the environments job stands in a project's classic release deployments (F-067): it reads them oldest first by
/// start time from <see cref="ReadFrom"/>, which moves on as it reads but never past a deployment still running.
/// </summary>
public sealed class ReleaseScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    public DateTimeOffset ReadFrom { get; set; }

    /// <summary>When a run last read the project's deployments to the newest (null: not yet).</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
