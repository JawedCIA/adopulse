using System.Globalization;
using System.Net;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Collector.Tests;

/// <summary>
/// F-081: pools belong to the server. Which pools an account sees depends on its pool permissions, so the agents and
/// queue jobs list pools through every collection, merge them by id, and read each pool once.
/// </summary>
public sealed class ServerPoolsTests
{
    private static readonly string[] _collections = ["Alpha", "Beta"];

    /// <summary>
    /// Alpha lists pools 1 and 2, Beta lists 1 and 3 (as permissions might allow). Each pool has one agent, id 10 × pool,
    /// busy with request 100 × pool. <paramref name="fail"/> answers a path with an error instead.
    /// </summary>
    private static FakeAdo Server(Func<string, HttpStatusCode?>? fail = null) => new((request, _) =>
    {
        var path = request.RequestUri!.AbsolutePath;
        if (fail?.Invoke(path) is { } status)
        {
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no\"}", status));
        }
        var collection = path.Split('/')[2];
        if (path.EndsWith("/pools", StringComparison.Ordinal))
        {
            var pools = collection == "Alpha"
                ? "{\"id\":1,\"name\":\"Shared\"},{\"id\":2,\"name\":\"Alpha only\"}"
                : "{\"id\":1,\"name\":\"Shared\"},{\"id\":3,\"name\":\"Beta only\"}";
            return Task.FromResult(FakeAdo.Json($"{{\"count\":2,\"value\":[{pools}]}}"));
        }
        var pool = int.Parse(path.Split('/')[^2], CultureInfo.InvariantCulture);
        return Task.FromResult(path.EndsWith("/agents", StringComparison.Ordinal)
            ? FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"id\":{pool * 10},\"name\":\"agent-{pool}\",\"status\":\"online\",\"enabled\":true,\"version\":\"3.230.0\",\"assignedRequest\":{{\"requestId\":{pool * 100}}}}}]}}")
            : FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"requestId\":{pool * 100},\"queueTime\":\"2026-11-16T08:50:00Z\",\"assignTime\":\"2026-11-16T08:51:00Z\"}}]}}"));
    });

    private static Task<CollectorHarness> StartAsync(ICollectorJob job) =>
        CollectorHarness.StartAsync(configure: services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob>(job);
        });

    private static AgentsJob Agents() => new AgentsJob(Microsoft.Extensions.Options.Options.Create(new CollectorOptions()));

    private static QueueJob Queue() => new QueueJob(Microsoft.Extensions.Options.Options.Create(new CollectorOptions()));

    private static async Task<(List<QueueSnapshot> Queues, List<JobWait> Waits)> QueueStoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        return (await db.QueueSnapshots.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken),
            await db.JobWaits.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
    }

    private static int Count(FakeAdo server, string suffix) => server.Paths.Count(path => path.EndsWith(suffix, StringComparison.Ordinal));

    [Fact]
    public async Task Agents_of_a_pool_seen_through_several_collections_are_stored_once_and_a_pool_seen_through_one_is_kept()
    {
        await using var harness = await StartAsync(Agents());
        await harness.AddProfileAsync("Server", _collections);
        var server = Server();
        harness.Clients.Serve("Server", () => server);

        await harness.TickAsync();
        var snapshots = await harness.SnapshotsAsync();
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal((CollectorRun.Succeeded, CollectorRun.AllCollections, 3), (run.Outcome, run.Collection, run.ItemCount));
        Assert.Equal([(1, 10), (2, 20), (3, 30)], snapshots.OrderBy(s => s.PoolId).Select(s => (s.PoolId, s.AgentId)));
        Assert.Equal(2, Count(server, "/pools"));
        Assert.Equal(1, Count(server, "/pools/1/agents"));
    }

    [Fact]
    public async Task Job_requests_of_a_shared_pool_are_read_once_and_each_wait_is_recorded_once()
    {
        await using var harness = await StartAsync(Queue());
        await harness.AddProfileAsync("Server", _collections);
        var server = Server();
        harness.Clients.Serve("Server", () => server);

        await harness.TickAsync();
        var (queues, waits) = await QueueStoredAsync(harness);

        Assert.Equal([1, 2, 3], queues.Select(q => q.PoolId).Order());
        Assert.Equal([100L, 200L, 300L], waits.Select(w => w.RequestId).Order());
        Assert.Equal(1, Count(server, "/pools/1/jobrequests"));
    }

    [Fact]
    public async Task When_listing_pools_through_any_collection_fails_the_run_fails_names_it_and_saves_nothing()
    {
        await using var harness = await StartAsync(Agents());
        await harness.AddProfileAsync("Server", _collections);
        harness.Clients.Serve("Server", () => Server(path => path.EndsWith("/Beta/_apis/distributedtask/pools", StringComparison.Ordinal) ? HttpStatusCode.Forbidden : null));

        await harness.TickAsync();
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal(CollectorRun.Failed, run.Outcome);
        Assert.Contains("Beta", run.Error, StringComparison.Ordinal);
        Assert.Empty(await harness.SnapshotsAsync());
    }

    [Fact]
    public async Task A_pool_read_that_fails_through_one_collection_is_read_through_the_next()
    {
        await using var harness = await StartAsync(Agents());
        await harness.AddProfileAsync("Server", _collections);
        harness.Clients.Serve("Server", () => Server(path => path.EndsWith("/Alpha/_apis/distributedtask/pools/1/agents", StringComparison.Ordinal) ? HttpStatusCode.NotFound : null));

        await harness.TickAsync();
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal(CollectorRun.Succeeded, run.Outcome);
        Assert.Contains(await harness.SnapshotsAsync(), s => s.PoolId == 1 && s.AgentId == 10);
    }

    [Fact]
    public async Task Server_wide_jobs_run_once_per_connection_and_other_jobs_once_per_collection()
    {
        var profile = new ConnectionProfile
        {
            Id = Guid.NewGuid(),
            Name = "Server",
            Kind = "Server",
            BaseUrl = "https://server.example.local/tfs",
            Collections = [.. _collections],
            ApiVersion = "7.0",
            AuthMode = "Pat",
            Version = Guid.NewGuid(),
        };

        var runs = CollectorScheduler.RunsOf(profile, [Agents(), Queue(), new BuildsJob(Microsoft.Extensions.Options.Options.Create(new CollectorOptions()), TimeProvider.System)]).ToList();

        Assert.Equal(
            [(CollectorRun.AllCollections, AgentsJob.JobName), (CollectorRun.AllCollections, QueueJob.JobName), ("Alpha", BuildsJob.JobName), ("Beta", BuildsJob.JobName)],
            runs.Select(r => (r.Collection, r.Job.Name)));
    }
}
