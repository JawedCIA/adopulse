using AdoPulse.AzureDevOps;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using AdoPulse.MockAdo;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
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
        await using var harness = await CollectorHarness.StartAsync();
        var profile = await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = _mockUrl, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();
        var snapshots = await harness.SnapshotsAsync();
        var run = Assert.Single(await harness.RunsAsync());

        Assert.Equal(CollectorRun.Succeeded, run.Outcome);
        Assert.Equal(18, run.ItemCount);
        Assert.Equal(18, snapshots.Count);
        Assert.Equal(12, snapshots.Count(snapshot => snapshot.PoolName == "Windows"));
        Assert.Equal(6, snapshots.Count(snapshot => snapshot.PoolName == "Linux"));
        Assert.All(snapshots, snapshot =>
        {
            Assert.Equal(profile.Id, snapshot.ProfileId);
            Assert.Equal("DefaultCollection", snapshot.Collection);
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
        await using var harness = await CollectorHarness.StartAsync();
        await harness.AddProfileAsync("Fake");
        harness.Clients.Serve("Fake", () => FakeAdo.OnePool(3));

        await harness.TickAsync();
        var snapshots = await harness.SnapshotsAsync();

        Assert.Equal([true, false, false], snapshots.OrderBy(snapshot => snapshot.AgentId).Select(snapshot => snapshot.Busy));
    }

    [Theory]
    [InlineData("notPermitted", "Agents and pools are not permitted for this account (from the last Test connection).")]
    [InlineData("notAvailable", "Agents and pools are not available on this server (from the last Test connection).")]
    public async Task A_profile_without_agents_and_pools_is_skipped_with_the_reason(string status, string reason)
    {
        await using var harness = await CollectorHarness.StartAsync();
        await harness.AddProfileAsync("NoAgents", null, new ProbeArea { Area = "distributedTask", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Equal(reason, run.Error);
        Assert.Empty(await harness.SnapshotsAsync());
    }
}
