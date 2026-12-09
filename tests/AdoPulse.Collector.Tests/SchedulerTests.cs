using AdoPulse.Collector.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdoPulse.Collector.Tests;

/// <summary>Criterion 1: jobs run on their interval and never overlap with themselves.</summary>
public sealed class SchedulerTests
{
    [Fact]
    public async Task Each_job_runs_for_every_profile_and_collection_as_soon_as_it_is_seen()
    {
        var job = new TestJob();
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha", ["DefaultCollection", "Second"]);
        await harness.AddProfileAsync("Beta");

        await harness.TickAsync();

        Assert.Equal(
            [("Alpha", "DefaultCollection"), ("Alpha", "Second"), ("Beta", "DefaultCollection")],
            job.Seen.Order());
        Assert.Equal(3, (await harness.RunsAsync()).Count);
    }

    [Fact]
    public async Task A_job_runs_again_only_once_its_interval_has_passed()
    {
        var job = new TestJob(intervalSeconds: 30);
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromSeconds(29));
        await harness.TickAsync();
        Assert.Equal(1, job.Runs);

        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        await harness.TickAsync();
        Assert.Equal(2, job.Runs);
    }

    [Fact]
    public async Task A_run_still_going_when_the_next_is_due_makes_that_next_run_skip_and_counts_it()
    {
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new TestJob(intervalSeconds: 30)
        {
            Behavior = (_, _) =>
            {
                started.TrySetResult();
                return release.Task;
            },
        };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        var profile = await harness.AddProfileAsync("Alpha");

        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);

        // The run started in the background: wait until it has reached the job before counting (F-099: on the job's
        // own signal, not a real-time poll).
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, job.Runs);
        Assert.Equal(2, harness.Scheduler.OverlapSkips(profile.Id, "DefaultCollection", "test"));

        release.SetResult(1);
        await harness.Scheduler.WhenIdleAsync();
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        await harness.TickAsync();
        Assert.Equal(2, job.Runs);
    }

    [Fact]
    public async Task A_disabled_job_never_runs()
    {
        var job = new TestJob(enabled: false);
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");

        await harness.TickAsync();

        Assert.Equal(0, job.Runs);
        Assert.Empty(await harness.RunsAsync());
    }

    [Fact]
    public async Task The_agents_interval_comes_from_configuration()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Agents:IntervalSeconds"] = "45",
            ["Collector:Jobs:Agents:Enabled"] = "false",
        });

        var agents = harness.Services.GetServices<ICollectorJob>().Single(job => job.Name == "agents");

        Assert.Equal(45, agents.Settings.IntervalSeconds);
        Assert.False(agents.Settings.Enabled);
    }

    [Theory]
    [InlineData("Collector:Jobs:Agents:IntervalSeconds", "9")]
    [InlineData("Collector:Jobs:Agents:IntervalSeconds", "3601")]
    [InlineData("Collector:RunTimeoutSeconds", "0")]
    [InlineData("Collector:MaxConcurrentRuns", "0")]
    [InlineData("Collector:Mode", "Sometimes")]
    public async Task Out_of_range_settings_are_refused_with_a_specific_error(string key, string value)
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?> { [key] = value });

        var error = Assert.Throws<OptionsValidationException>(() => harness.Services.GetRequiredService<IOptions<CollectorOptions>>().Value);

        Assert.Contains(key.Split(':')[^1], error.Message, StringComparison.Ordinal);
    }
}
