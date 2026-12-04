using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>
/// F-084: the AgentHours migration sums the agent snapshots already stored into one row per agent per UTC hour, so the
/// Agents page's 24-hour and 7-day views keep the history collected before the upgrade.
/// </summary>
public sealed class AgentHoursMigrationTests
{
    private const string Before = "20261203154943_JobWaitAgent";
    private static readonly Guid _profile = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a");
    private static readonly Guid _other = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly DateTimeOffset _nine = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Sums_each_agents_snapshots_per_hour_with_one_state_each()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedToAsync(Before);
        await using (var context = database.NewContext())
        {
            // Agent 1 in the 09:00 hour: busy, idle, offline, disabled, and disabled while offline (counts as disabled).
            await AgentAsync(context, _profile, 1, _nine, "online", enabled: true, busy: true);
            await AgentAsync(context, _profile, 1, _nine.AddMinutes(10), "online", enabled: true, busy: false);
            await AgentAsync(context, _profile, 1, _nine.AddMinutes(20), "offline", enabled: true, busy: false);
            await AgentAsync(context, _profile, 1, _nine.AddMinutes(30), "online", enabled: false, busy: true);
            await AgentAsync(context, _profile, 1, _nine.AddMinutes(59).AddSeconds(59), "offline", enabled: false, busy: false);
            // The next hour starts a new row; another connection's agent 1 is its own.
            await AgentAsync(context, _profile, 1, _nine.AddHours(1), "online", enabled: true, busy: true);
            await AgentAsync(context, _other, 1, _nine, "online", enabled: true, busy: false);
        }

        await using (var migrate = database.NewContext())
        {
            await migrate.Database.MigrateAsync(TestContext.Current.CancellationToken);
        }

        await using var after = database.NewContext();
        var hours = await after.AgentHours.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, hours.Count);
        var nine = Assert.Single(hours, hour => hour.ProfileId == _profile && hour.Hour == _nine);
        Assert.Equal((5, 1, 1, 1, 2), (nine.Captures, nine.Busy, nine.Idle, nine.Offline, nine.Disabled));
        Assert.Equal(("Linux", "agent-1", 1, 1), (nine.PoolName, nine.AgentName, nine.PoolId, nine.AgentId));
        var ten = Assert.Single(hours, hour => hour.ProfileId == _profile && hour.Hour == _nine.AddHours(1));
        Assert.Equal((1, 1), (ten.Captures, ten.Busy));
        var other = Assert.Single(hours, hour => hour.ProfileId == _other);
        Assert.Equal((1, 1), (other.Captures, other.Idle));
    }

    private static Task<int> AgentAsync(DbContext context, Guid profile, int agent, DateTimeOffset at, string status, bool enabled, bool busy) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "AgentSnapshots" ("ProfileId", "PoolId", "PoolName", "AgentId", "AgentName", "Status", "Enabled", "Busy", "Version", "CapturedAt")
            VALUES ($p, 1, 'Linux', $a, $n, $s, $e, $b, '4.0', $at)
            """,
            [Param("$p", profile), Param("$a", agent), Param("$n", $"agent-{agent}"), Param("$s", status),
             Param("$e", enabled ? 1 : 0), Param("$b", busy ? 1 : 0), Param("$at", at.UtcTicks)],
            TestContext.Current.CancellationToken);

    private static SqliteParameter Param(string name, object value) => new(name, value);
}
