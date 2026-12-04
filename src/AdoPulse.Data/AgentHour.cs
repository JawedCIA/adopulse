namespace AdoPulse.Data;

/// <summary>
/// One agent's hour (F-084): how many agent snapshots it had in the UTC hour and how many found it in each state, as
/// on the capacity donut (disabled, then offline, then busy, otherwise idle). The agents job adds each capture to the
/// current hour, so the Agents page's 24-hour and 7-day views read one row per agent per hour, not every snapshot.
/// </summary>
public sealed class AgentHour
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public int PoolId { get; set; }

    public required string PoolName { get; set; }

    public int AgentId { get; set; }

    public required string AgentName { get; set; }

    /// <summary>The hour's start, UTC.</summary>
    public DateTimeOffset Hour { get; set; }

    /// <summary>The agent's snapshots in the hour; the four states add up to it.</summary>
    public int Captures { get; set; }

    public int Busy { get; set; }

    public int Idle { get; set; }

    public int Offline { get; set; }

    public int Disabled { get; set; }

    /// <summary>The start of the UTC hour that holds a time.</summary>
    public static DateTimeOffset HourOf(DateTimeOffset at) =>
        new(at.UtcTicks - (at.UtcTicks % TimeSpan.TicksPerHour), TimeSpan.Zero);
}
