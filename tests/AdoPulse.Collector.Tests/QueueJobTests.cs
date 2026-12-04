using AdoPulse.AzureDevOps;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using AdoPulse.MockAdo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AdoPulse.Collector.Tests;

/// <summary>F-031 criterion 1: the queue job.</summary>
public sealed class QueueJobTests
{
    private const string Pat = "example-pat-for-queue-tests";
    private static readonly DateTimeOffset _t = new(2026, 11, 16, 8, 0, 0, TimeSpan.Zero);

    private static string Time(DateTimeOffset? at) => at is null ? "null" : $"\"{at.Value:O}\"";

    private static string Request(long id, DateTimeOffset queued, DateTimeOffset? assigned = null, DateTimeOffset? finished = null) =>
        $"{{\"requestId\":{id},\"queueTime\":{Time(queued)},\"assignTime\":{Time(assigned)},\"finishTime\":{Time(finished)}}}";

    /// <summary>Pools "Linux" (1) and "Windows" (2); each pool's job requests come from the given function, read on every call.</summary>
    private static FakeAdo Server(Func<int, string[]> requests) => new((request, _) =>
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path.EndsWith("/pools", StringComparison.Ordinal))
        {
            return Task.FromResult(FakeAdo.Json("{\"count\":2,\"value\":[{\"id\":1,\"name\":\"Linux\"},{\"id\":2,\"name\":\"Windows\"}]}"));
        }
        var poolId = int.Parse(path.Split('/')[^2], System.Globalization.CultureInfo.InvariantCulture);
        var items = requests(poolId);
        return Task.FromResult(FakeAdo.Json($"{{\"count\":{items.Length},\"value\":[{string.Join(',', items)}]}}"));
    });

    private static Task<CollectorHarness> StartAsync() =>
        CollectorHarness.StartAsync(configure: services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, QueueJob>();
        });

    private static async Task<(List<QueueSnapshot> Queues, List<JobWait> Waits)> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        return (await db.QueueSnapshots.AsNoTracking().OrderBy(q => q.Id).ToListAsync(TestContext.Current.CancellationToken),
            await db.JobWaits.AsNoTracking().OrderBy(w => w.Id).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Counts_queued_and_running_jobs_per_pool_and_the_oldest_queued_time()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Busy");
        harness.Clients.Serve("Busy", () => Server(pool => pool == 1
            ?
            [
                Request(1, _t.AddMinutes(-9)),                                         // queued, the oldest
                Request(2, _t.AddMinutes(-3)),                                         // queued
                Request(3, _t.AddMinutes(-20), _t.AddMinutes(-19)),                    // running
                Request(4, _t.AddMinutes(-40), _t.AddMinutes(-39), _t.AddMinutes(-30)), // finished
                Request(5, _t.AddMinutes(-15), null, _t.AddMinutes(-14)),              // cancelled before an agent took it
            ]
            : []));

        await harness.TickAsync();
        var (queues, _) = await StoredAsync(harness);
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal(CollectorRun.Succeeded, run.Outcome);
        Assert.Equal(2, queues.Count);
        var linux = queues.Single(q => q.PoolName == "Linux");
        Assert.Equal((profile.Id, 1), (linux.ProfileId, linux.PoolId));
        Assert.Equal((2, 1, _t.AddMinutes(-9)), (linux.Queued, linux.Running, linux.OldestQueuedAt));
        Assert.Equal(harness.Clock.GetUtcNow(), linux.CapturedAt);
        var windows = queues.Single(q => q.PoolName == "Windows");
        Assert.Equal((0, 0, (DateTimeOffset?)null), (windows.Queued, windows.Running, windows.OldestQueuedAt));
    }

    [Fact]
    public async Task Records_each_assigned_jobs_wait_once_and_never_again()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        harness.Clients.Serve("Busy", () => Server(pool => pool == 1
            ?
            [
                Request(3, _t.AddMinutes(-20), _t.AddMinutes(-19)),
                Request(4, _t.AddMinutes(-40), _t.AddMinutes(-39).AddSeconds(-30), _t.AddMinutes(-30)),
                Request(5, _t.AddMinutes(-15), null, _t.AddMinutes(-14)),
            ]
            : []));

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var (_, waits) = await StoredAsync(harness);

        var runs = await harness.RunsAsync();
        Assert.Equal(2, runs.Count);
        // The second run must not try to store the same waits again (the unique index would fail it).
        Assert.All(runs, run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.Equal([3L, 4L], waits.Select(w => w.RequestId).Order());
        var three = waits.Single(w => w.RequestId == 3);
        Assert.Equal((1, _t.AddMinutes(-20), _t.AddMinutes(-19), 60d), (three.PoolId, three.QueuedAt, three.AssignedAt, three.WaitSeconds));
        Assert.Equal(30d, waits.Single(w => w.RequestId == 4).WaitSeconds);
    }

    [Fact]
    public async Task Stores_the_agent_that_took_each_job_and_none_when_no_agent_is_reserved()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        var reserved = Request(3, _t.AddMinutes(-20), _t.AddMinutes(-19))
            .Replace("}", ",\"reservedAgent\":{\"id\":7,\"name\":\"build-07\",\"status\":\"online\"}}", StringComparison.Ordinal);
        harness.Clients.Serve("Busy", () => Server(pool => pool == 1
            ? [reserved, Request(4, _t.AddMinutes(-40), _t.AddMinutes(-39))]
            : []));

        await harness.TickAsync();
        var (_, waits) = await StoredAsync(harness);

        var three = waits.Single(w => w.RequestId == 3);
        Assert.Equal((7, "build-07"), (three.AgentId, three.AgentName));
        var four = waits.Single(w => w.RequestId == 4);
        Assert.Equal(((int?)null, (string?)null), (four.AgentId, four.AgentName));
    }

    [Fact]
    public async Task A_queued_job_gets_its_wait_once_an_agent_takes_it()
    {
        var assigned = false;
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        harness.Clients.Serve("Busy", () => Server(pool => pool == 2
            ? [assigned ? Request(8, _t.AddMinutes(-2), _t.AddMinutes(2)) : Request(8, _t.AddMinutes(-2))]
            : []));

        await harness.TickAsync();
        Assert.Empty((await StoredAsync(harness)).Waits);

        assigned = true;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        var wait = Assert.Single((await StoredAsync(harness)).Waits);
        Assert.Equal((2, 8L, 240d), (wait.PoolId, wait.RequestId, wait.WaitSeconds));
    }

    [Fact]
    public async Task A_clock_skewed_assignment_before_queueing_counts_as_no_wait()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        harness.Clients.Serve("Busy", () => Server(pool => pool == 1 ? [Request(9, _t, _t.AddSeconds(-5))] : []));

        await harness.TickAsync();

        Assert.Equal(0d, Assert.Single((await StoredAsync(harness)).Waits).WaitSeconds);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_agents_and_pools_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoAgents", null, new ProbeArea { Area = "distributedTask", Status = status });

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Skipped, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Empty((await StoredAsync(harness)).Queues);
    }

    [Fact]
    public async Task Is_registered_with_a_30_second_default_and_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Queue:IntervalSeconds"] = "60",
        });

        var queue = harness.Services.GetServices<ICollectorJob>().Single(job => job.Name == "queue");
        var defaults = new CollectorOptions().Jobs.Queue;

        Assert.Equal((true, 30), (defaults.Enabled, defaults.IntervalSeconds));
        Assert.Equal(60, queue.Settings.IntervalSeconds);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public void Refuses_an_interval_out_of_range(int seconds)
    {
        var options = new CollectorOptions();
        options.Jobs.Queue.IntervalSeconds = seconds;

        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Collector:Jobs:Queue:IntervalSeconds", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_both_pools_from_the_mock()
    {
        await using var mock = await StartMockAsync();
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = mock.Url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();
        var (queues, waits) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(["Linux", "Windows"], queues.Select(q => q.PoolName).Order());
        Assert.All(queues, q => Assert.True(q.Queued >= 0 && q.Running >= 0));
        Assert.All(waits, w => Assert.True(w.WaitSeconds >= 0 && w.AssignedAt >= w.QueuedAt));
    }

    private static async Task<MockServer> StartMockAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(MockHost).Assembly.GetName().Name,
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MockAdo:Pat"] = Pat,
            ["MockAdo:AdminKey"] = "example-admin-key-for-queue-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        var app = builder.Build();
        MockHost.ConfigurePipeline(app);
        await app.StartAsync();
        var url = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
        return new MockServer(app, url);
    }

    private sealed record MockServer(WebApplication App, Uri Url) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }
}
