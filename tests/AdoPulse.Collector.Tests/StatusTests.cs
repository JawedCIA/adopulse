using System.Net;
using AdoPulse.Collector.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Collector.Tests;

/// <summary>Criterion 5: collector lag and state per profile, collection, and job.</summary>
public sealed class StatusTests
{
    private static async Task<CollectorJobStatus> StatusAsync(CollectorHarness harness, string profile, string job = "test")
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var all = await scope.ServiceProvider.GetRequiredService<CollectorStatusQuery>().GetAsync(TestContext.Current.CancellationToken);
        return Assert.Single(all, status => status.ProfileName == profile && status.Job == job);
    }

    [Fact]
    public async Task A_profile_not_collected_yet_is_never()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(new TestJob()));
        await harness.AddProfileAsync("Alpha");

        var status = await StatusAsync(harness, "Alpha");

        Assert.Equal("never", status.State);
        Assert.Null(status.LagSeconds);
        Assert.Equal(30, status.IntervalSeconds);
    }

    [Fact]
    public async Task A_recent_success_is_ok_with_its_lag_and_item_count()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(new TestJob()));
        await harness.AddProfileAsync("Alpha");
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromSeconds(12));

        var status = await StatusAsync(harness, "Alpha");

        Assert.Equal("ok", status.State);
        Assert.Equal(12, status.LagSeconds);
        Assert.Equal(5, status.ItemCount);
        Assert.NotNull(status.LastSuccessAt);
    }

    [Fact]
    public async Task No_success_within_three_intervals_is_late()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(new TestJob(intervalSeconds: 30)));
        await harness.AddProfileAsync("Alpha");
        await harness.TickAsync();

        harness.Clock.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal("ok", (await StatusAsync(harness, "Alpha")).State);
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal("late", (await StatusAsync(harness, "Alpha")).State);
    }

    [Fact]
    public async Task A_failed_last_run_is_failing_with_its_error()
    {
        await using var harness = await CollectorHarness.StartAsync();
        await harness.AddProfileAsync("Refused");
        harness.Clients.Serve("Refused", () => FakeAdo.Always(HttpStatusCode.Unauthorized));
        await harness.TickAsync();

        var status = await StatusAsync(harness, "Refused", "agents");

        Assert.Equal("failing", status.State);
        Assert.Equal("Could not list agent pools through DefaultCollection: Azure DevOps refused the credentials (401).", status.LastError);
        Assert.Null(status.LastSuccessAt);
    }

    [Fact]
    public async Task A_skipped_job_says_skipped_with_its_reason()
    {
        var job = new TestJob { Skip = _ => "Not permitted." };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");
        await harness.TickAsync();

        var status = await StatusAsync(harness, "Alpha");

        Assert.Equal("skipped", status.State);
        Assert.Equal("Not permitted.", status.LastError);
    }

    [Fact]
    public async Task Overlap_skips_are_reported()
    {
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = new TestJob { Behavior = (_, _) => release.Task };
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.OnlyJobs(job));
        await harness.AddProfileAsync("Alpha");
        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        await harness.Scheduler.RunDueAsync(TestContext.Current.CancellationToken);

        var status = await StatusAsync(harness, "Alpha");

        Assert.Equal(1, status.OverlapSkips);
        release.SetResult(1);
        await harness.Scheduler.WhenIdleAsync();
    }
}
