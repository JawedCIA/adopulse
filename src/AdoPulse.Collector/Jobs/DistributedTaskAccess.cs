using AdoPulse.Data;

namespace AdoPulse.Collector.Jobs;

/// <summary>Jobs that read agents, pools, or job requests skip profiles whose last probe found them out of reach.</summary>
internal static class DistributedTaskAccess
{
    public static string? SkipReason(ConnectionProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return profile.ProbeAreas.FirstOrDefault(area => area.Area == "distributedTask")?.Status switch
        {
            "notPermitted" => "Agents and pools are not permitted for this account (from the last Test connection).",
            "notAvailable" => "Agents and pools are not available on this server (from the last Test connection).",
            _ => null,
        };
    }
}
