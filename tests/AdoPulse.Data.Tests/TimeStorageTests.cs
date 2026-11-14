using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data.Tests;

public sealed class TimeStorageTests
{
    private static readonly DateTimeOffset _noon = new(2026, 3, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Times_are_stored_and_read_back_in_utc()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.AgentSnapshots.Add(Snapshots.Agent(new DateTimeOffset(2026, 3, 2, 14, 0, 0, TimeSpan.FromHours(2))));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var stored = await read.AgentSnapshots.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(_noon, stored.CapturedAt);
        Assert.Equal(TimeSpan.Zero, stored.CapturedAt.Offset);
    }

    [Fact]
    public async Task Range_queries_and_ordering_work_on_sqlite()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.AgentSnapshots.AddRange(
                Snapshots.Agent(_noon.AddHours(1)),
                Snapshots.Agent(new DateTimeOffset(2026, 3, 2, 13, 30, 0, TimeSpan.FromHours(2))),
                Snapshots.Agent(_noon.AddHours(-2)));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var recent = await read.AgentSnapshots
            .Where(snapshot => snapshot.CapturedAt >= _noon.AddMinutes(-30))
            .OrderBy(snapshot => snapshot.CapturedAt)
            .Select(snapshot => snapshot.CapturedAt)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal([_noon.AddMinutes(-30), _noon.AddHours(1)], recent);
    }

    [Fact]
    public async Task Nullable_times_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.CollectorRuns.AddRange(Snapshots.Run(_noon, finishedAt: null), Snapshots.Run(_noon, finishedAt: _noon.AddSeconds(3)));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var finished = await read.CollectorRuns.Where(run => run.FinishedAt != null).SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(_noon.AddSeconds(3), finished.FinishedAt);
    }
}
