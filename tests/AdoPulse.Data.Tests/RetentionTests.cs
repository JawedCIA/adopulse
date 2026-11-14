using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

public sealed class RetentionTests
{
    private static readonly DateTimeOffset _now = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    private static RetentionService Service(AdoPulseDbContext context, TimeProvider clock, int batchSize = 1000) =>
        new(context, clock, Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { AgentSnapshotDays = 90, CollectorRunDays = 30, BatchSize = batchSize },
        }));

    private static async Task SeedAsync(SqliteTestDatabase database)
    {
        await using var context = database.NewContext();
        context.AgentSnapshots.AddRange(
            Snapshots.Agent(_now.AddDays(-91)),
            Snapshots.Agent(_now.AddDays(-90).AddMinutes(1)),
            Snapshots.Agent(_now.AddDays(-10)));
        context.CollectorRuns.AddRange(
            Snapshots.Run(_now.AddDays(-31), _now.AddDays(-31)),
            Snapshots.Run(_now.AddDays(-29), _now.AddDays(-29)));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Deletes_rows_older_than_each_window_and_keeps_the_rest()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await SeedAsync(database);
        await using var context = database.NewContext();

        var result = await Service(context, new FakeClock(_now)).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.AgentSnapshotsDeleted);
        Assert.Equal(1, result.CollectorRunsDeleted);
        Assert.Equal(2, await context.AgentSnapshots.CountAsync(TestContext.Current.CancellationToken));
        Assert.All(await context.CollectorRuns.ToListAsync(TestContext.Current.CancellationToken),
            run => Assert.True(run.StartedAt > _now.AddDays(-30)));
    }

    [Fact]
    public async Task Cutoff_follows_the_clock()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await SeedAsync(database);
        await using var context = database.NewContext();

        var result = await Service(context, new FakeClock(_now.AddDays(100))).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, result.AgentSnapshotsDeleted);
        Assert.Equal(2, result.CollectorRunsDeleted);
    }

    [Fact]
    public async Task Deletes_in_batches()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.AgentSnapshots.AddRange(Enumerable.Range(1, 5).Select(day => Snapshots.Agent(_now.AddDays(-100 - day))));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var deletes = new DeleteCounter();
        await using var context = database.NewContext(deletes);

        var result = await Service(context, new FakeClock(_now), batchSize: 2).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(5, result.AgentSnapshotsDeleted);
        Assert.Equal(0, await context.AgentSnapshots.CountAsync(TestContext.Current.CancellationToken));
        Assert.True(deletes.AgentSnapshotDeletes >= 3, $"Expected at least 3 batched deletes, saw {deletes.AgentSnapshotDeletes}.");
    }

    private sealed class DeleteCounter : DbCommandInterceptor
    {
        public int AgentSnapshotDeletes { get; private set; }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("DELETE", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("AgentSnapshots", StringComparison.Ordinal))
            {
                AgentSnapshotDeletes++;
            }
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
