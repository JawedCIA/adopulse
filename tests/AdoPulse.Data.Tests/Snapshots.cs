namespace AdoPulse.Data.Tests;

/// <summary>Test rows with obviously fake values.</summary>
internal static class Snapshots
{
    public static readonly Guid ProfileId = new("6e0f7a0c-0000-4000-8000-000000000001");

    public static AgentSnapshot Agent(DateTimeOffset capturedAt) => new()
    {
        ProfileId = ProfileId,
        Collection = "DefaultCollection",
        PoolId = 1,
        PoolName = "Windows",
        AgentId = 1,
        AgentName = "agent-win-01",
        Status = "online",
        Enabled = true,
        Busy = false,
        Version = "3.248.0",
        CapturedAt = capturedAt,
    };

    public static CollectorRun Run(DateTimeOffset startedAt, DateTimeOffset? finishedAt) => new()
    {
        ProfileId = ProfileId,
        Collection = "DefaultCollection",
        Job = "agents",
        StartedAt = startedAt,
        FinishedAt = finishedAt,
        ItemCount = 3,
    };
}
