namespace AdoPulse.Data.Migrations;

/// <summary>
/// The data step of the AgentHours migration (F-084), kept apart from the generated file so it can be read and tested:
/// it sums the agent snapshots already stored into one row per agent per UTC hour, so the Agents page's 24-hour and
/// 7-day views show the history collected before the upgrade. Times are stored as UTC ticks; an hour is 36,000,000,000.
/// Each snapshot has one state, as on the capacity donut: disabled, then offline, then busy, otherwise idle.
/// </summary>
public static class AgentHoursData
{
    public const string FillFromSnapshots = """
        INSERT INTO "AgentHours" ("ProfileId", "PoolId", "PoolName", "AgentId", "AgentName", "Hour", "Captures", "Busy", "Idle", "Offline", "Disabled")
        SELECT "ProfileId", "PoolId", MAX("PoolName"), "AgentId", MAX("AgentName"),
               "CapturedAt" - ("CapturedAt" % 36000000000) AS "HourStart",
               COUNT(*),
               SUM(CASE WHEN "Enabled" = 1 AND "Status" = 'online' AND "Busy" = 1 THEN 1 ELSE 0 END),
               SUM(CASE WHEN "Enabled" = 1 AND "Status" = 'online' AND "Busy" = 0 THEN 1 ELSE 0 END),
               SUM(CASE WHEN "Enabled" = 1 AND "Status" <> 'online' THEN 1 ELSE 0 END),
               SUM(CASE WHEN "Enabled" = 0 THEN 1 ELSE 0 END)
        FROM "AgentSnapshots"
        GROUP BY "ProfileId", "PoolId", "AgentId", "HourStart";
        """;
}
