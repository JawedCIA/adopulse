using System.Net;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;

namespace AdoPulse.Collector.Tests;

/// <summary>Criteria 3 and 4: every run is recorded, and one failing profile never holds back the others.</summary>
public sealed class RunRecordTests
{
    private const string Sentinel = "sentinel-secret-in-a-response-8c2f";

    [Fact]
    public async Task A_successful_run_records_start_end_count_and_outcome()
    {
        var job = new TestJob { Behavior = (_, _) => Task.FromResult(7) };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        var profile = await harness.AddProfileAsync("Alpha");

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(profile.Id, run.ProfileId);
        Assert.Equal("DefaultCollection", run.Collection);
        Assert.Equal("test", run.Job);
        Assert.Equal(harness.Clock.GetUtcNow(), run.StartedAt);
        Assert.NotNull(run.FinishedAt);
        Assert.Equal(7, run.ItemCount);
        Assert.Equal(CollectorRun.Succeeded, run.Outcome);
        Assert.Null(run.Error);
    }

    [Fact]
    public async Task A_failing_profile_records_a_secret_free_error_and_the_others_still_run()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        await harness.AddProfileAsync("Refused");
        await harness.AddProfileAsync("Down");
        await harness.AddProfileAsync("Healthy");
        harness.Clients.Serve("Refused", () => FakeAdo.Always(HttpStatusCode.Unauthorized, $"{{\"message\":\"{Sentinel}\"}}"));
        harness.Clients.Serve("Down", () => new FakeAdo((_, _) => throw new HttpRequestException(Sentinel)));
        harness.Clients.Serve("Healthy", () => FakeAdo.OnePool(3));

        await harness.TickAsync();
        var runs = await harness.RunsAsync();

        Assert.Equal(3, runs.Count);
        Assert.All(runs, run => Assert.DoesNotContain(Sentinel, run.Error ?? "", StringComparison.Ordinal));
        Assert.Equal(2, runs.Count(run => run.Outcome == CollectorRun.Failed));
        Assert.Contains(runs, run => run.Error == "Could not list agent pools through DefaultCollection: Azure DevOps refused the credentials (401).");
        Assert.Contains(runs, run => run.Error == "Could not list agent pools through DefaultCollection: Azure DevOps could not be reached.");
        var healthy = Assert.Single(runs, run => run.Outcome == CollectorRun.Succeeded);
        Assert.Equal(3, healthy.ItemCount);
        Assert.Equal(3, (await harness.SnapshotsAsync()).Count);
    }

    [Fact]
    public async Task A_slow_profile_does_not_delay_the_others()
    {
        var slow = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new TestJob { Behavior = (context, _) => context.Profile.Name == "Slow" ? slow.Task : Task.FromResult(1) };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Slow");
        await harness.AddProfileAsync("Fast");

        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);
        // The slow run is held open, so it cannot finish; its record is written on its own schedule, so wait for both.
        await WaitUntilAsync(async () => await harness.RunsAsync() is var seen
            && seen.Any(run => run.Outcome == CollectorRun.Succeeded) && seen.Any(run => run.Outcome is null));

        var runs = await harness.RunsAsync();
        Assert.Contains(runs, run => run.Outcome == CollectorRun.Succeeded);
        Assert.Contains(runs, run => run.Outcome is null);
        slow.SetResult(1);
        await harness.Scheduler.WhenIdleAsync();
    }

    [Fact]
    public async Task A_run_that_hangs_is_ended_by_the_time_limit()
    {
        TestClock? clock = null;
        // The job's 2 seconds pass on the clock the run limit counts on (F-099), then it waits for ever.
        var job = new TestJob
        {
            Behavior = async (_, cancel) =>
            {
                clock?.Elapse(TimeSpan.FromSeconds(2));
                await Task.Delay(Timeout.Infinite, cancel);
                return 0;
            },
        };
        await using var harness = await CollectorHarness.StartAsync(
            new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "1" }, CollectorHarness.OnlyJobs(job));
        clock = harness.Clock;
        await harness.AddProfileAsync("Alpha");

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Failed, run.Outcome);
        Assert.Equal("The run took longer than 1 seconds and was stopped.", run.Error);
    }

    [Fact]
    public async Task Stopping_the_collector_marks_an_in_flight_run_as_stopped()
    {
        var job = new TestJob { Behavior = async (_, cancel) => { await Task.Delay(Timeout.Infinite, cancel); return 0; } };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");
        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);

        await harness.Scheduler.StopAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Stopped, run.Outcome);
        Assert.NotNull(run.FinishedAt);
    }

    [Fact]
    public async Task An_unexpected_error_is_recorded_by_type_only()
    {
        var job = new TestJob { Behavior = (_, _) => throw new InvalidOperationException(Sentinel) };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Failed, run.Outcome);
        Assert.Equal("Unexpected error (InvalidOperationException).", run.Error);
    }

    [Fact]
    public async Task A_job_that_does_not_apply_is_recorded_as_skipped_with_its_reason()
    {
        var job = new TestJob { Skip = profile => profile.Name == "NoAgents" ? "Not permitted." : null };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("NoAgents");

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Equal("Not permitted.", run.Error);
        Assert.Equal(0, job.Runs);
        Assert.Equal(0, harness.Clients.Created);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        // Up to 30 seconds, so a busy machine cannot fail it (F-099); it returns as soon as the condition holds.
        for (var attempt = 0; attempt < 1200; attempt++)
        {
            if (await condition())
            {
                return;
            }
            await Task.Delay(25, TestContext.Current.CancellationToken);
        }
        Assert.Fail("The condition was not met in time.");
    }
}
