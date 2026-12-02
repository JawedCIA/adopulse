namespace AdoPulse.Data.Migrations;

/// <summary>
/// The data steps of the ServerWidePools migration (F-081), kept apart from the generated file so they can be read
/// and tested. Before it, AdoPulse read pools through each collection and stored the same server-wide pool once per
/// collection. Each step works per connection profile and pool.
/// </summary>
public static class ServerWidePoolsData
{
    /// <summary>Keeps, for each pool, the agent snapshots of the collection with the most of them (ties: the first name).</summary>
    public const string KeepFullestAgentSeries = """
        CREATE TEMP TABLE "f081_keep" AS
        SELECT "ProfileId", "PoolId", "Collection" FROM (
            SELECT "ProfileId", "PoolId", "Collection",
                   ROW_NUMBER() OVER (PARTITION BY "ProfileId", "PoolId" ORDER BY COUNT(*) DESC, "Collection") AS "Rank"
            FROM "AgentSnapshots" GROUP BY "ProfileId", "PoolId", "Collection")
        WHERE "Rank" = 1;
        DELETE FROM "AgentSnapshots" WHERE NOT EXISTS (
            SELECT 1 FROM "f081_keep" AS k
            WHERE k."ProfileId" = "AgentSnapshots"."ProfileId" AND k."PoolId" = "AgentSnapshots"."PoolId"
              AND k."Collection" = "AgentSnapshots"."Collection");
        DROP TABLE "f081_keep";
        """;

    /// <summary>The same for queue snapshots.</summary>
    public const string KeepFullestQueueSeries = """
        CREATE TEMP TABLE "f081_keep" AS
        SELECT "ProfileId", "PoolId", "Collection" FROM (
            SELECT "ProfileId", "PoolId", "Collection",
                   ROW_NUMBER() OVER (PARTITION BY "ProfileId", "PoolId" ORDER BY COUNT(*) DESC, "Collection") AS "Rank"
            FROM "QueueSnapshots" GROUP BY "ProfileId", "PoolId", "Collection")
        WHERE "Rank" = 1;
        DELETE FROM "QueueSnapshots" WHERE NOT EXISTS (
            SELECT 1 FROM "f081_keep" AS k
            WHERE k."ProfileId" = "QueueSnapshots"."ProfileId" AND k."PoolId" = "QueueSnapshots"."PoolId"
              AND k."Collection" = "QueueSnapshots"."Collection");
        DROP TABLE "f081_keep";
        """;

    /// <summary>A job request is server-wide too: keeps its first recorded wait, whichever collection recorded it.</summary>
    public const string KeepOneWaitPerRequest = """
        DELETE FROM "JobWaits" WHERE "Id" NOT IN (
            SELECT MIN("Id") FROM "JobWaits" GROUP BY "ProfileId", "PoolId", "RequestId");
        """;

    /// <summary>
    /// Pool alerts were keyed "collection/poolId". Of the open ones for the same pool, the first opened stays open; the
    /// rest are resolved now. A migration sends no notifications.
    /// </summary>
    public const string ResolveDuplicatePoolAlerts = """
        UPDATE "Alerts"
        SET "ResolvedAt" = (CAST(strftime('%s', 'now') AS INTEGER) * 10000000) + 621355968000000000
        WHERE "ResolvedAt" IS NULL AND "Condition" IN ('idleAgents', 'agentsOffline') AND instr("SubjectKey", '/') > 0
          AND "Id" NOT IN (
            SELECT MIN("Id") FROM "Alerts"
            WHERE "ResolvedAt" IS NULL AND "Condition" IN ('idleAgents', 'agentsOffline') AND instr("SubjectKey", '/') > 0
            GROUP BY "ProfileId", "Condition", substr("SubjectKey", instr("SubjectKey", '/') + 1));
        """;

    /// <summary>The open pool alert left for each pool takes the new key, the pool id alone, so it carries on.</summary>
    public const string RekeyPoolAlerts = """
        UPDATE "Alerts"
        SET "SubjectKey" = substr("SubjectKey", instr("SubjectKey", '/') + 1)
        WHERE "ResolvedAt" IS NULL AND "Condition" IN ('idleAgents', 'agentsOffline') AND instr("SubjectKey", '/') > 0;
        """;
}
