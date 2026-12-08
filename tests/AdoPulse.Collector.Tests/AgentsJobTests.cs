using AdoPulse.AzureDevOps;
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

/// <summary>Criterion 2: the agents job, against the real mock over a real socket.</summary>
public sealed class AgentsJobTests : IAsyncLifetime
{
    private const string Pat = "example-pat-for-collector-tests";
    private static readonly string[] _statuses = ["online", "offline"];

    private WebApplication? _mock;
    private Uri _mockUrl = null!;

    public async ValueTask InitializeAsync()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-collector-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        _mock = builder.Build();
        MockHost.ConfigurePipeline(_mock);
        await _mock.StartAsync();
        _mockUrl = new Uri(_mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
    }

    public async ValueTask DisposeAsync()
    {
        if (_mock is not null)
        {
            await _mock.StopAsync();
            await _mock.DisposeAsync();
        }
    }

    [Fact]
    public async Task Writes_one_snapshot_per_agent_from_the_mock()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        var profile = await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = _mockUrl, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();
        var snapshots = await harness.SnapshotsAsync();
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal(CollectorRun.Succeeded, run.Outcome);
        Assert.Equal(CollectorRun.AllCollections, run.Collection);
        Assert.Equal(18, run.ItemCount);
        Assert.Equal(18, snapshots.Count);
        Assert.Equal(12, snapshots.Count(snapshot => snapshot.PoolName == "Windows"));
        Assert.Equal(6, snapshots.Count(snapshot => snapshot.PoolName == "Linux"));
        Assert.All(snapshots, snapshot =>
        {
            Assert.Equal(profile.Id, snapshot.ProfileId);
            Assert.Contains(snapshot.Status, _statuses);
            Assert.False(string.IsNullOrEmpty(snapshot.AgentName));
            Assert.False(string.IsNullOrEmpty(snapshot.Version));
            Assert.Equal(harness.Clock.GetUtcNow(), snapshot.CapturedAt);
        });
        Assert.Equal(18, snapshots.Select(snapshot => (snapshot.PoolId, snapshot.AgentId)).Distinct().Count());
    }

    [Fact]
    public async Task Busy_means_the_agent_had_an_assigned_request()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        await harness.AddProfileAsync("Fake");
        harness.Clients.Serve("Fake", () => FakeAdo.OnePool(3));

        await harness.TickAsync();
        var snapshots = await harness.SnapshotsAsync();

        Assert.Equal([true, false, false], snapshots.OrderBy(snapshot => snapshot.AgentId).Select(snapshot => snapshot.Busy));
    }

    [Fact]
    public async Task Adds_each_capture_to_the_agents_hour_and_starts_a_new_row_each_hour()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        var profile = await harness.AddProfileAsync("Fake");
        harness.Clients.Serve("Fake", () => FakeAdo.OnePool(3));

        await harness.TickAsync();                              // 09:00:00
        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        await harness.TickAsync();                              // 09:00:30, the same hour
        harness.Clock.Advance(TimeSpan.FromHours(1));
        await harness.TickAsync();                              // 10:00:30, the next hour
        await using var scope = harness.Services.CreateAsyncScope();
        var hours = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AgentHours.AsNoTracking()
            .OrderBy(hour => hour.Hour).ThenBy(hour => hour.AgentId).ToListAsync(TestContext.Current.CancellationToken);

        var nine = new DateTimeOffset(2026, 11, 16, 9, 0, 0, TimeSpan.Zero);
        Assert.Equal(6, hours.Count);
        Assert.All(hours, hour => Assert.Equal(profile.Id, hour.ProfileId));
        Assert.Equal([nine, nine, nine, nine.AddHours(1), nine.AddHours(1), nine.AddHours(1)], hours.Select(hour => hour.Hour));
        Assert.Equal([2, 2, 2, 1, 1, 1], hours.Select(hour => hour.Captures));
        // Agent 1 is busy (it has an assigned request), the others idle; the states add up to the captures.
        Assert.Equal([2, 0, 0, 1, 0, 0], hours.Select(hour => hour.Busy));
        Assert.Equal([0, 2, 2, 0, 1, 1], hours.Select(hour => hour.Idle));
        Assert.All(hours, hour => Assert.Equal(hour.Captures, hour.Busy + hour.Idle + hour.Offline + hour.Disabled));
    }

    [Fact]
    public async Task The_current_job_the_last_job_and_the_status_change_are_kept()
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        await harness.AddProfileAsync("Fake");
        harness.Clients.Serve("Fake", () => new FakeAdo((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/pools", StringComparison.Ordinal)
            ? FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":1,\"name\":\"Linux\"}]}")
            : FakeAdo.Json("""
                {"count":2,"value":[
                  {"id":1,"name":"busy-agent","status":"online","enabled":true,"version":"3.230.0",
                   "statusChangedOn":"2026-11-16T08:00:00Z",
                   "assignedRequest":{"requestId":7,"queueTime":"2026-11-16T08:58:00Z","assignTime":"2026-11-16T08:59:00Z",
                     "definition":{"id":12,"name":"Nightly"},"owner":{"id":901,"name":"20261116.3"}},
                   "lastCompletedRequest":{"requestId":6,"result":"failed","finishTime":"2026-11-16T08:40:00Z",
                     "definition":{"id":12,"name":"Nightly"}}},
                  {"id":2,"name":"offline-agent","status":"offline","enabled":true,"version":"3.229.0",
                   "statusChangedOn":"2026-11-16T07:00:00Z"}
                ]}
                """))));

        await harness.TickAsync();
        var snapshots = (await harness.SnapshotsAsync()).OrderBy(snapshot => snapshot.AgentId).ToList();

        var busy = snapshots[0];
        Assert.Equal("Nightly", busy.CurrentJobName);
        Assert.Equal("20261116.3", busy.CurrentRunName);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 8, 59, 0, TimeSpan.Zero), busy.CurrentJobStartedAt);
        Assert.Equal("failed", busy.LastJobResult);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 8, 40, 0, TimeSpan.Zero), busy.LastJobFinishedAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 8, 0, 0, TimeSpan.Zero), busy.StatusChangedAt);
        var offline = snapshots[1];
        Assert.Null(offline.CurrentJobName);
        Assert.Null(offline.CurrentRunName);
        Assert.Null(offline.CurrentJobStartedAt);
        Assert.Null(offline.LastJobResult);
        Assert.Null(offline.LastJobFinishedAt);
        Assert.Equal(new DateTimeOffset(2026, 11, 16, 7, 0, 0, TimeSpan.Zero), offline.StatusChangedAt);
    }

    [Fact]
    public async Task The_os_description_and_agent_os_are_kept_cut_to_256_characters_and_none_when_missing()
    {
        var longDescription = "Linux " + new string('x', 300);
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        await harness.AddProfileAsync("Fake");
        harness.Clients.Serve("Fake", () => new FakeAdo((request, _) => Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith("/pools", StringComparison.Ordinal)
            ? FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":1,\"name\":\"Mixed\"}]}")
            : FakeAdo.Json($$$"""
                {"count":3,"value":[
                  {"id":1,"name":"windows-1","status":"online","enabled":true,"version":"3.230.0",
                   "osDescription":"Microsoft Windows 10.0.20348","systemCapabilities":{"Agent.OS":"Windows_NT","Agent.Name":"windows-1"}},
                  {"id":2,"name":"linux-1","status":"online","enabled":true,"version":"3.230.0",
                   "osDescription":"{{{longDescription}}}","systemCapabilities":{"Agent.OS":"Linux"}},
                  {"id":3,"name":"bare-1","status":"offline","enabled":true,"version":"3.230.0"}
                ]}
                """))));

        await harness.TickAsync();
        var snapshots = (await harness.SnapshotsAsync()).OrderBy(snapshot => snapshot.AgentId).ToList();

        Assert.Equal("Microsoft Windows 10.0.20348", snapshots[0].OsDescription);
        Assert.Equal("Windows_NT", snapshots[0].AgentOs);
        Assert.Equal(longDescription[..256], snapshots[1].OsDescription);
        Assert.Equal("Linux", snapshots[1].AgentOs);
        Assert.Null(snapshots[2].OsDescription);
        Assert.Null(snapshots[2].AgentOs);
    }

    [Theory]
    [InlineData("notPermitted", "Agents and pools are not permitted for this account (from the last Test connection).")]
    [InlineData("notAvailable", "Agents and pools are not available on this server (from the last Test connection).")]
    public async Task A_profile_without_agents_and_pools_is_skipped_with_the_reason(string status, string reason)
    {
        await using var harness = await CollectorHarness.StartAsync(configure: CollectorHarness.AgentsJobOnly);
        await harness.AddProfileAsync("NoAgents", null, new ProbeArea { Area = "distributedTask", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Equal(reason, run.Error);
        Assert.Empty(await harness.SnapshotsAsync());
    }
}
