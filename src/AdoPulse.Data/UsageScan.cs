namespace AdoPulse.Data;

/// <summary>Where the usage job (F-050) has read up to, per project and kind of activity.</summary>
public sealed class UsageScan
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public required string Collection { get; set; }

    public required string Project { get; set; }

    /// <summary>One of <see cref="UserActivity.Kinds"/>.</summary>
    public required string Kind { get; set; }

    /// <summary>Activity from this time on is still to be read.</summary>
    public DateTimeOffset Since { get; set; }

    /// <summary>When a run last read this kind through to the present.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}
