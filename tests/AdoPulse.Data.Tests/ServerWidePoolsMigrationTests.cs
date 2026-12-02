using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

/// <summary>
/// F-081: before ServerWidePools, the same server-wide pool was stored once per collection. The migration keeps one
/// copy per pool: the fullest series, one wait per job request, and one open alert per pool under its new key.
/// </summary>
public sealed class ServerWidePoolsMigrationTests
{
    private const string Before = "20261201125013_InventoryJob";
    private static readonly Guid _profile = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a");
    private static readonly Guid _other = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly DateTimeOffset _start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Keeps_the_fullest_series_of_each_pool_and_drops_the_copies()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedToAsync(Before);
        await using (var context = database.NewContext())
        {
            // Pool 1: three captures through DefaultCollection, two through Archive. Pool 2: only through Archive.
            for (var i = 0; i < 3; i++)
            {
                await AgentAsync(context, _profile, "DefaultCollection", 1, _start.AddMinutes(i));
                await QueueAsync(context, _profile, "DefaultCollection", 1, _start.AddMinutes(i));
            }
            for (var i = 0; i < 2; i++)
            {
                await AgentAsync(context, _profile, "Archive", 1, _start.AddMinutes(10 + i));
                await QueueAsync(context, _profile, "Archive", 1, _start.AddMinutes(10 + i));
                await AgentAsync(context, _profile, "Archive", 2, _start.AddMinutes(10 + i));
                await QueueAsync(context, _profile, "Archive", 2, _start.AddMinutes(10 + i));
            }
            // Another connection's pool 1 is its own and is left alone.
            await AgentAsync(context, _other, "Archive", 1, _start);
            await QueueAsync(context, _other, "Archive", 1, _start);
        }

        await MigrateAsync(database);

        await using var after = database.NewContext();
        var agents = await after.AgentSnapshots.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, agents.Count(a => a.ProfileId == _profile && a.PoolId == 1));
        Assert.All(agents.Where(a => a.ProfileId == _profile && a.PoolId == 1), a => Assert.True(a.CapturedAt < _start.AddMinutes(10)));
        Assert.Equal(2, agents.Count(a => a.ProfileId == _profile && a.PoolId == 2));
        Assert.Single(agents, a => a.ProfileId == _other);

        var queues = await after.QueueSnapshots.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, queues.Count(q => q.ProfileId == _profile && q.PoolId == 1));
        Assert.Equal(2, queues.Count(q => q.ProfileId == _profile && q.PoolId == 2));
        Assert.Single(queues, q => q.ProfileId == _other);
    }

    [Fact]
    public async Task Keeps_one_wait_per_job_request()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedToAsync(Before);
        await using (var context = database.NewContext())
        {
            // Request 7 was seen through both collections; request 8 through one.
            await WaitAsync(context, "DefaultCollection", 1, 7, 30);
            await WaitAsync(context, "Archive", 1, 7, 30);
            await WaitAsync(context, "Archive", 1, 8, 60);
        }

        await MigrateAsync(database);

        await using var after = database.NewContext();
        var waits = await after.JobWaits.AsNoTracking().OrderBy(w => w.RequestId).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([7L, 8L], waits.Select(w => w.RequestId));
    }

    [Fact]
    public async Task Leaves_one_open_alert_per_pool_under_the_pool_key_and_resolves_the_copies()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedToAsync(Before);
        await using (var context = database.NewContext())
        {
            await AlertAsync(context, "idleAgents", "DefaultCollection/1", resolved: false);
            await AlertAsync(context, "idleAgents", "Archive/1", resolved: false);
            await AlertAsync(context, "agentsOffline", "Archive/2", resolved: false);
            await AlertAsync(context, "agentsOffline", "DefaultCollection/2", resolved: true);
            await AlertAsync(context, "productionDeploymentFailed", "DefaultCollection/release/4", resolved: false);
        }

        await MigrateAsync(database);

        await using var after = database.NewContext();
        var open = await after.Alerts.AsNoTracking().Where(a => a.ResolvedAt == null)
            .OrderBy(a => a.Id).Select(a => new { a.Condition, a.SubjectKey }).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(
            [new { Condition = "idleAgents", SubjectKey = "1" }, new { Condition = "agentsOffline", SubjectKey = "2" },
             new { Condition = "productionDeploymentFailed", SubjectKey = "DefaultCollection/release/4" }],
            open);
        var copy = await after.Alerts.AsNoTracking().SingleAsync(a => a.SubjectKey == "Archive/1", TestContext.Current.CancellationToken);
        Assert.NotNull(copy.ResolvedAt);
        Assert.Equal(5, await after.Alerts.CountAsync(TestContext.Current.CancellationToken));
    }

    private static async Task MigrateAsync(SqliteTestDatabase database)
    {
        await using var context = database.NewContext();
        await context.Database.MigrateAsync(TestContext.Current.CancellationToken);
    }

    private static Task<int> AgentAsync(DbContext context, Guid profile, string collection, int pool, DateTimeOffset at) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "AgentSnapshots" ("ProfileId", "Collection", "PoolId", "PoolName", "AgentId", "AgentName", "Status", "Enabled", "Busy", "Version", "CapturedAt")
            VALUES ($p, $c, $pool, 'Pool', 1, 'agent-1', 'online', 1, 0, '4.0', $at)
            """,
            [Param("$p", profile), Param("$c", collection), Param("$pool", pool), Param("$at", at.UtcTicks)],
            TestContext.Current.CancellationToken);

    private static Task<int> QueueAsync(DbContext context, Guid profile, string collection, int pool, DateTimeOffset at) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "QueueSnapshots" ("ProfileId", "Collection", "PoolId", "PoolName", "Queued", "Running", "CapturedAt")
            VALUES ($p, $c, $pool, 'Pool', 0, 0, $at)
            """,
            [Param("$p", profile), Param("$c", collection), Param("$pool", pool), Param("$at", at.UtcTicks)],
            TestContext.Current.CancellationToken);

    private static Task<int> WaitAsync(DbContext context, string collection, int pool, long request, double seconds) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "JobWaits" ("ProfileId", "Collection", "PoolId", "RequestId", "QueuedAt", "AssignedAt", "WaitSeconds")
            VALUES ($p, $c, $pool, $r, $q, $a, $s)
            """,
            [Param("$p", _profile), Param("$c", collection), Param("$pool", pool), Param("$r", request),
             Param("$q", _start.UtcTicks), Param("$a", _start.AddSeconds(seconds).UtcTicks), Param("$s", seconds)],
            TestContext.Current.CancellationToken);

    private static Task<int> AlertAsync(DbContext context, string condition, string key, bool resolved) =>
        context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO "Alerts" ("ProfileId", "Condition", "SubjectKey", "Subject", "Summary", "OpenedAt", "ResolvedAt")
            VALUES ($p, $c, $k, 'Pool', 'summary', $o, $r)
            """,
            [Param("$p", _profile), Param("$c", condition), Param("$k", key), Param("$o", _start.UtcTicks),
             Param("$r", resolved ? _start.AddMinutes(5).UtcTicks : DBNull.Value)],
            TestContext.Current.CancellationToken);

    private static SqliteParameter Param(string name, object value) =>
        new(name, value is Guid guid ? guid.ToString().ToUpperInvariant() : value);
}
