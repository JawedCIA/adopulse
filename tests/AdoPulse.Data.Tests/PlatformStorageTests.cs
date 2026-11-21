using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-051: per-minute request totals, platform checks, projects in a pending state, and their retention.</summary>
public sealed class PlatformStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000051");
    private static readonly DateTimeOffset _now = new(2026, 11, 21, 9, 0, 0, TimeSpan.Zero);

    private static PlatformMinute Minute(DateTimeOffset minute, string area = "build") => new()
    {
        ProfileId = _profile,
        Minute = minute,
        Area = area,
        Successes = 10,
        ServerErrors = 1,
        TotalMilliseconds = 2400,
        MaxMilliseconds = 900,
        Latency = [3, 4, 2, 1, 1, 0, 0, 0, 0],
    };

    private static PlatformCheck Check(DateTimeOffset at) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        CheckedAt = at,
        Outcome = "success",
        DurationMilliseconds = 120,
    };

    [Fact]
    public async Task Minutes_checks_and_pending_projects_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.PlatformMinutes.Add(Minute(_now));
            write.PlatformChecks.Add(Check(_now));
            write.PendingProjects.Add(new PendingProject
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                ProjectId = "6ce954b1-ce1f-45d1-b94d-e6bf2464ba2c",
                Name = "Migration Sandbox",
                State = "createPending",
                LastUpdateTime = _now.AddHours(-3),
                SeenAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var minute = await read.PlatformMinutes.SingleAsync(TestContext.Current.CancellationToken);
        var check = await read.PlatformChecks.SingleAsync(TestContext.Current.CancellationToken);
        var pending = await read.PendingProjects.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((_now, "build", 10, 1, 2400L, 900L), (minute.Minute, minute.Area, minute.Successes, minute.ServerErrors, minute.TotalMilliseconds, minute.MaxMilliseconds));
        Assert.Equal([3, 4, 2, 1, 1, 0, 0, 0, 0], minute.Latency);
        Assert.Equal(PlatformMinute.LatencyBoundsMilliseconds.Count + 1, minute.Latency.Length);
        Assert.Equal((true, 120L), (check.Succeeded, check.DurationMilliseconds));
        Assert.Equal(("Migration Sandbox", "createPending", (DateTimeOffset?)_now.AddHours(-3)), (pending.Name, pending.State, pending.LastUpdateTime));
    }

    [Fact]
    public async Task A_minute_is_stored_once_per_connection_and_area()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.PlatformMinutes.AddRange(Minute(_now), Minute(_now));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.PlatformMinutes.AddRange(Minute(_now), Minute(_now, "wit"), Minute(_now.AddMinutes(1)));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_minutes_and_checks_older_than_their_window_which_defaults_to_14_days()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.PlatformMinutes.AddRange(Minute(_now.AddDays(-10)), Minute(_now.AddDays(-2)));
            seed.PlatformChecks.AddRange(Check(_now.AddDays(-10)), Check(_now.AddDays(-2)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { PlatformDays = 7 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(14, new RetentionOptions().PlatformDays);
        Assert.Equal((1, 1), (result.PlatformMinutesDeleted, result.PlatformChecksDeleted));
        Assert.Single(await context.PlatformMinutes.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Single(await context.PlatformChecks.ToListAsync(TestContext.Current.CancellationToken));
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.PlatformDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:PlatformDays", StringComparison.Ordinal));
    }
}
