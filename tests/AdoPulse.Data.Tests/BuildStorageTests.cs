using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace AdoPulse.Data.Tests;

/// <summary>F-032: completed builds, running build snapshots, captures, and their retention.</summary>
public sealed class BuildStorageTests
{
    private static readonly Guid _profile = Guid.Parse("4f7d2c1a-0000-0000-0000-000000000032");
    private static readonly DateTimeOffset _now = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    private static CompletedBuild Completed(int buildId, DateTimeOffset finishedAt, string collection = "DefaultCollection") => new()
    {
        ProfileId = _profile,
        Collection = collection,
        ProjectName = "Platform",
        BuildId = buildId,
        DefinitionId = 7,
        DefinitionName = "Platform CI",
        BuildNumber = $"20261118.{buildId}",
        QueueTime = finishedAt.AddMinutes(-12),
        StartTime = finishedAt.AddMinutes(-10),
        FinishTime = finishedAt,
        Result = "succeeded",
    };

    private static RunningBuild Running(DateTimeOffset capturedAt) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        ProjectName = "Platform",
        BuildId = 41,
        DefinitionId = 7,
        DefinitionName = "Platform CI",
        BuildNumber = "20261118.41",
        StartTime = capturedAt.AddMinutes(-3),
        CapturedAt = capturedAt,
        Stages =
        [
            new RunningStage { Name = "Build", Order = 1, State = "completed", Result = "succeeded" },
            new RunningStage { Name = "Deploy", Order = 2, State = "inProgress", Result = null },
        ],
    };

    private static BuildsCapture Capture(DateTimeOffset at) => new()
    {
        ProfileId = _profile,
        Collection = "DefaultCollection",
        CapturedAt = at,
        Running = 1,
    };

    [Fact]
    public async Task Builds_running_snapshots_with_stages_and_captures_round_trip()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            write.CompletedBuilds.Add(Completed(40, _now));
            write.RunningBuilds.Add(Running(_now));
            write.BuildsCaptures.Add(Capture(_now));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var completed = await read.CompletedBuilds.SingleAsync(TestContext.Current.CancellationToken);
        var running = await read.RunningBuilds.SingleAsync(TestContext.Current.CancellationToken);
        var capture = await read.BuildsCaptures.SingleAsync(TestContext.Current.CancellationToken);

        Assert.Equal((40, "Platform CI", _now.AddMinutes(-10), _now, "succeeded"),
            (completed.BuildId, completed.DefinitionName, completed.StartTime, completed.FinishTime, completed.Result));
        Assert.Equal(
            [("Build", 1, "completed", (string?)"succeeded"), ("Deploy", 2, "inProgress", null)],
            running.Stages.Select(stage => (stage.Name, stage.Order, stage.State, stage.Result)));
        Assert.Equal((_now, 1), (capture.CapturedAt, capture.Running));
    }

    [Fact]
    public async Task A_failed_build_keeps_its_failing_stage_job_task_and_message()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var write = database.NewContext())
        {
            var failed = Completed(40, _now);
            failed.Result = "failed";
            failed.FailureDetails = CompletedBuild.DetailsRead;
            failed.FailedStage = "Build";
            failed.FailedJob = "Linux";
            failed.FailedTask = "Test";
            failed.FailureMessage = "Test failed.";
            write.CompletedBuilds.AddRange(failed, Completed(41, _now));
            await write.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using var read = database.NewContext();
        var builds = await read.CompletedBuilds.OrderBy(build => build.BuildId).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(("read", "Build", "Linux", "Test", "Test failed."),
            (builds[0].FailureDetails, builds[0].FailedStage, builds[0].FailedJob, builds[0].FailedTask, builds[0].FailureMessage));
        // A build whose details were never read has none.
        Assert.Equal(((string?)null, (string?)null), (builds[1].FailureDetails, builds[1].FailedTask));
    }

    [Fact]
    public async Task A_completed_build_is_stored_once_per_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.CompletedBuilds.AddRange(Completed(40, _now), Completed(40, _now.AddMinutes(1)));

        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task The_same_build_id_may_appear_in_another_collection()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using var context = database.NewContext();
        context.CompletedBuilds.AddRange(Completed(40, _now), Completed(40, _now, collection: "Second"));

        await context.SaveChangesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, await context.CompletedBuilds.CountAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Retention_removes_old_builds_snapshots_and_captures_each_by_its_own_window()
    {
        await using var database = await SqliteTestDatabase.CreateMigratedAsync();
        await using (var seed = database.NewContext())
        {
            // 15 days old: inside the 20-day completed build window, outside the 10-day snapshot window.
            seed.CompletedBuilds.AddRange(Completed(1, _now.AddDays(-25)), Completed(2, _now.AddDays(-15)));
            seed.RunningBuilds.AddRange(Running(_now.AddDays(-15)), Running(_now.AddDays(-5)));
            seed.BuildsCaptures.AddRange(Capture(_now.AddDays(-15)), Capture(_now.AddDays(-5)));
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await using var context = database.NewContext();
        var service = new RetentionService(context, new FakeClock(_now), Options.Create(new DatabaseOptions
        {
            Provider = "Sqlite",
            ConnectionString = "Data Source=:memory:",
            Retention = { CompletedBuildDays = 20, RunningBuildDays = 10 },
        }));

        var result = await service.PurgeAsync(TestContext.Current.CancellationToken);

        Assert.Equal((1, 1, 1), (result.CompletedBuildsDeleted, result.RunningBuildsDeleted, result.BuildsCapturesDeleted));
        Assert.Equal(2, (await context.CompletedBuilds.SingleAsync(TestContext.Current.CancellationToken)).BuildId);
        Assert.Equal(_now.AddDays(-5), (await context.RunningBuilds.SingleAsync(TestContext.Current.CancellationToken)).CapturedAt);
        Assert.Equal(_now.AddDays(-5), (await context.BuildsCaptures.SingleAsync(TestContext.Current.CancellationToken)).CapturedAt);
    }

    [Theory]
    [InlineData("CompletedBuildDays")]
    [InlineData("RunningBuildDays")]
    public void Retention_windows_must_be_at_least_a_day(string setting)
    {
        var options = new DatabaseOptions { Provider = "Sqlite", ConnectionString = "Data Source=:memory:" };
        if (setting == "CompletedBuildDays")
        {
            options.Retention.CompletedBuildDays = 0;
        }
        else
        {
            options.Retention.RunningBuildDays = 0;
        }

        Assert.Contains(options.Validate(), error => error.Contains($"Database:Retention:{setting}", StringComparison.Ordinal));
    }

    [Fact]
    public void Both_windows_default_to_90_days()
    {
        var retention = new RetentionOptions();

        Assert.Equal((90, 90), (retention.CompletedBuildDays, retention.RunningBuildDays));
    }
}
