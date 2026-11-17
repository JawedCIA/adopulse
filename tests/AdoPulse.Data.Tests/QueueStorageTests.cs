using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-031: queue snapshots and job waits, and their retention.</summary>
public sealed class QueueStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000031");
    private static readonly DateTimeOffset _now = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    private static QueueSnapshot Queue(DateTimeOffset at, int queued = 2) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        PoolId = 1,
        PoolName = "Linux",
        Queued = queued,
        Running = 3,
        OldestQueuedAt = at.AddMinutes(-4),
        CapturedAt = at,
    };

    private static JobWait Wait(long requestId, DateTimeOffset assignedAt, int poolId = 1) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        PoolId = poolId,
        RequestId = requestId,
        QueuedAt = assignedAt.AddSeconds(-42),
        AssignedAt = assignedAt,
        WaitSeconds = 42,
    };

    [Fact]
    public async Task Queue_snapshots_and_job_waits_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.QueueSnapshots.Add(Queue(_now));
            write.JobWaits.Add(Wait(7, _now));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var queue = await read.QueueSnapshots.SingleAsync(TestContext.Current.CancellationToken);
        var wait = await read.JobWaits.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((2, 3, _now.AddMinutes(-4), _now), (queue.Queued, queue.Running, queue.OldestQueuedAt, queue.CapturedAt));
        Assert.Equal((7L, _now.AddSeconds(-42), _now, 42d), (wait.RequestId, wait.QueuedAt, wait.AssignedAt, wait.WaitSeconds));
    }

    [Fact]
    public async Task A_job_request_is_stored_once_per_pool()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.JobWaits.AddRange(Wait(7, _now), Wait(7, _now.AddMinutes(1)));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_same_request_id_may_appear_in_another_pool()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.JobWaits.AddRange(Wait(7, _now, poolId: 1), Wait(7, _now, poolId: 2));

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, await context.JobWaits.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Retention_removes_old_queue_snapshots_and_job_waits()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.QueueSnapshots.AddRange(Queue(_now.AddDays(-15)), Queue(_now.AddDays(-5)));
            // 15 days old: inside the 20-day job wait window, outside the 10-day queue snapshot window.
            seed.JobWaits.AddRange(Wait(1, _now.AddDays(-25)), Wait(2, _now.AddDays(-15)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { QueueSnapshotDays = 10, JobWaitDays = 20 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.QueueSnapshotsDeleted);
        Assert.Equal(1, result.JobWaitsDeleted);
        Assert.Equal(_now.AddDays(-5), (await context.QueueSnapshots.SingleAsync(TestContext.Current.CancellationToken)).CapturedAt);
        Assert.Equal(2, (await context.JobWaits.SingleAsync(TestContext.Current.CancellationToken)).RequestId);
    }

    [Theory]
    [InlineData("QueueSnapshotDays")]
    [InlineData("JobWaitDays")]
    public void Retention_windows_must_be_at_least_a_day(string setting)
    {
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        if (setting == "QueueSnapshotDays")
        {
            options.Retention.QueueSnapshotDays = 0;
        }
        else
        {
            options.Retention.JobWaitDays = 0;
        }

        Assert.Contains(options.Validate(), error => error.Contains($"Database:Retention:{setting}", StringComparison.Ordinal));
    }

    [Fact]
    public void Both_windows_default_to_90_days()
    {
        var retention = new RetentionOptions();

        Assert.Equal((90, 90), (retention.QueueSnapshotDays, retention.JobWaitDays));
    }
}
