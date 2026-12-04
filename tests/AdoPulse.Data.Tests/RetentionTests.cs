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
    public async Task Deletes_agent_hours_that_ended_before_the_snapshot_window_and_keeps_the_hour_it_starts_in()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        // The cutoff is 90 days before 00:00 on 1 June, so 00:00 on 3 March: the hour before it goes, that hour stays.
        var cutoff = _now.AddDays(-90);
        await using (var seed = database.NewContext())
        {
            seed.AgentHours.AddRange(Hour(cutoff.AddHours(-1), 1), Hour(cutoff, 2), Hour(_now.AddDays(-1), 3));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();

        var result = await Service(context, new FakeClock(_now.AddMinutes(30))).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.AgentHoursDeleted);
        Assert.Equal([2, 3], await context.AgentHours.OrderBy(hour => hour.AgentId).Select(hour => hour.AgentId).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Deletes_task_usage_of_runs_finished_before_the_completed_build_window()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var cutoff = _now.AddDays(-new DatabaseOptions().Retention.CompletedBuildDays);
        await using (var seed = database.NewContext())
        {
            seed.TaskUsages.AddRange(Usage(1, cutoff.AddMinutes(-1)), Usage(2, cutoff.AddMinutes(1)));
            seed.TaskUsageReads.AddRange(Read(1, cutoff.AddMinutes(-1)), Read(2, cutoff.AddMinutes(1)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();

        var result = await Service(context, new FakeClock(_now)).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, 1), (result.TaskUsagesDeleted, result.TaskUsageReadsDeleted));
        Assert.Equal([2], await context.TaskUsages.Select(usage => usage.DefinitionId).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal([2], await context.TaskUsageReads.Select(read => read.DefinitionId).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Deletes_active_deployment_snapshots_and_scans_older_than_the_running_build_window()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        var cutoff = _now.AddDays(-new DatabaseOptions().Retention.RunningBuildDays);
        var profile = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a");
        ActiveDeployment Active(string project, DateTimeOffset captured) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            Project = project,
            Environment = "Production",
            Pipeline = "Deploy",
            State = ActiveDeploymentStates.InProgress,
            CapturedAt = captured,
        };
        ActiveDeploymentScan Scan(string project, DateTimeOffset tried) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            Project = project,
            TriedAt = tried,
            ReadAt = tried,
        };
        await using (var seed = database.NewContext())
        {
            seed.ActiveDeployments.AddRange(Active("Old", cutoff.AddMinutes(-1)), Active("New", cutoff.AddMinutes(1)));
            seed.ActiveDeploymentScans.AddRange(Scan("Old", cutoff.AddMinutes(-1)), Scan("New", cutoff.AddMinutes(1)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();

        var result = await Service(context, new FakeClock(_now)).PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, 1), (result.ActiveDeploymentsDeleted, result.ActiveDeploymentScansDeleted));
        Assert.Equal(["New"], await context.ActiveDeployments.Select(deployment => deployment.Project).ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["New"], await context.ActiveDeploymentScans.Select(scan => scan.Project).ToListAsync(TestContext.Current.CancellationToken));
    }

    private static TaskUsage Usage(int definitionId, DateTimeOffset finished) => new()
    {
        ProfileId = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a"),
        Collection = "DefaultCollection",
        Project = "Platform",
        DefinitionId = definitionId,
        DefinitionName = $"Pipeline {definitionId}",
        TaskId = Guid.Parse("a0f00001-0000-4000-8000-000000000001"),
        TaskName = "NuGetCommand",
        TaskVersion = "2.247.1",
        BuildId = definitionId * 10,
        BuildNumber = $"20260601.{definitionId}",
        FinishTime = finished,
    };

    private static TaskUsageRead Read(int definitionId, DateTimeOffset finished) => new()
    {
        ProfileId = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a"),
        Collection = "DefaultCollection",
        Project = "Platform",
        DefinitionId = definitionId,
        BuildId = definitionId * 10,
        FinishTime = finished,
        ReadAt = finished,
    };

    private static AgentHour Hour(DateTimeOffset hour, int agentId) => new()
    {
        ProfileId = Guid.Parse("8d4f9939-c606-43e7-a12d-3cfa0393157a"),
        PoolId = 1,
        PoolName = "Linux",
        AgentId = agentId,
        AgentName = $"agent-{agentId}",
        Hour = hour,
        Captures = 1,
        Idle = 1,
    };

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
