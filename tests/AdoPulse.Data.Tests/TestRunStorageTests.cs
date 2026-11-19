using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-042: test runs, flaky test snapshots, the tests scan position, and test run retention.</summary>
public sealed class TestRunStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000042");
    private static readonly DateTimeOffset _now = new(2026, 11, 19, 9, 0, 0, TimeSpan.Zero);

    private static TestRunRecord Run(int id, DateTimeOffset completed, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        RunId = id,
        Project = "Platform",
        DefinitionId = 7,
        PipelineName = "Platform CI",
        BuildId = 4000 + id,
        State = "Completed",
        Total = 40,
        Passed = 38,
        Failed = 2,
        NotApplicable = 0,
        Incomplete = 0,
        CompletedDate = completed,
        DurationSeconds = 120,
    };

    [Fact]
    public async Task Runs_flaky_tests_and_scans_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.TestRunRecords.Add(Run(1, _now));
            write.FlakyTests.Add(new FlakyTest
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                WindowDays = 7,
                PipelineName = "Platform CI",
                TestName = "Orders_Retry_Flaky007",
                ContainerName = "PlatformCI.Tests.dll",
                Passed = 7,
                Failed = 3,
                FlakyMarked = 0,
                ComputedAt = _now,
            });
            write.TestsScans.Add(new TestsScan
            {
                ProfileId = _profile,
                Collection = "DefaultCollection",
                Project = "Platform",
                UpdatedSince = _now.AddDays(-1),
                FlakyRefreshedAt = _now,
            });
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var run = await read.TestRunRecords.SingleAsync(TestContext.Current.CancellationToken);
        var flaky = await read.FlakyTests.SingleAsync(TestContext.Current.CancellationToken);
        var scan = await read.TestsScans.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, "Platform CI", 4001, 40, 38, 2, _now, 120d), (run.RunId, run.PipelineName, run.BuildId, run.Total, run.Passed, run.Failed, run.CompletedDate, run.DurationSeconds));
        Assert.Equal((7, "Orders_Retry_Flaky007", 7, 3), (flaky.WindowDays, flaky.TestName, flaky.Passed, flaky.Failed));
        Assert.Equal((_now.AddDays(-1), (DateTimeOffset?)_now), (scan.UpdatedSince, scan.FlakyRefreshedAt));
    }

    [Fact]
    public async Task A_run_is_stored_once_per_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.TestRunRecords.AddRange(Run(1, _now), Run(1, _now.AddMinutes(1)));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));

        await using var other = database.NewContext();
        other.TestRunRecords.AddRange(Run(1, _now), Run(1, _now, collection: "Second"));
        await other.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Retention_removes_test_runs_older_than_their_window_which_defaults_to_90_days()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            seed.TestRunRecords.AddRange(Run(1, _now.AddDays(-25)), Run(2, _now.AddDays(-15)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { TestRunDays = 20 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, result.TestRunsDeleted);
        Assert.Equal(2, (await context.TestRunRecords.SingleAsync(TestContext.Current.CancellationToken)).RunId);
        Assert.Equal(90, new RetentionOptions().TestRunDays);
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        options.Retention.TestRunDays = 0;
        Assert.Contains(options.Validate(), error => error.Contains("Database:Retention:TestRunDays", StringComparison.Ordinal));
    }
}
