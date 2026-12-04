using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using AdoPulse.Api.Connections;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.AzureDevOps;
using AdoPulse.Collector;
using AdoPulse.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace AdoPulse.Api.Tests.Collector;

/// <summary>Criteria 5 and 6: the status API, and where the collector runs.</summary>
[Trait("Category", "Integration")]
public sealed class CollectorApiTests : IDisposable
{
    private static readonly string[] _two = ["DefaultCollection", "Archive"];
    private readonly List<IDisposable> _owned = [];

    public void Dispose()
    {
        foreach (var item in Enumerable.Reverse(_owned))
        {
            item.Dispose();
        }
    }

    private WebApplicationFactory<Program> Api(string mode, IAdoTransportProvider? transport = null)
    {
        var api = new TestApi(new Dictionary<string, string?> { ["Collector:Mode"] = mode });
        _owned.Add(api);
        var factory = api.Factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            if (transport is not null)
            {
                services.AddSingleton(transport);
            }
        }));
        _owned.Add(factory);
        return factory;
    }

    private static HttpClient As(WebApplicationFactory<Program> factory, string user, string group)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(TestSignInHandler.UserHeader, user);
        client.DefaultRequestHeaders.Add(TestSignInHandler.GroupsHeader, group);
        client.DefaultRequestHeaders.Add(AdoPulse.Api.Security.AntiforgeryHeader.Name, AdoPulse.Api.Security.AntiforgeryHeader.Value);
        return client;
    }

    private static async Task<JsonElement> StatusAsync(HttpClient client) =>
        await client.GetFromJsonAsync<JsonElement>("/api/collector/status", TestContext.Current.CancellationToken);

    [Fact]
    public async Task Viewers_see_each_job_for_each_profile_and_collection()
    {
        var factory = Api("Disabled");
        using var admin = As(factory, "alice", ConnectionApi.Admins);
        await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        using var viewer = As(factory, "victor", ConnectionApi.Viewers);

        var status = await StatusAsync(viewer);

        var jobs = status.EnumerateArray().ToList();
        Assert.Equal(["activeDeployments", "agents", "attachments", "builds", "environments", "inventory", "platform", "pullRequests", "queue", "taskUsage", "tests", "usage", "workItems"], jobs.Select(job => job.GetProperty("job").GetString()).Order());
        Assert.All(jobs, job =>
        {
            Assert.Equal("Mock ADO", job.GetProperty("profileName").GetString());
            // Agents and queue are server-wide (F-081): their status row has no collection.
            Assert.Equal(job.GetProperty("job").GetString() is "agents" or "queue" ? null : "DefaultCollection", job.GetProperty("collection").GetString());
            Assert.Equal("never", job.GetProperty("state").GetString());
            Assert.Equal(job.GetProperty("job").GetString() switch { "builds" => 60, "workItems" => 900, "tests" => 300, "pullRequests" => 300, "attachments" => 900, "platform" => 60, "usage" => 900, "environments" => 900, "inventory" => 900, "taskUsage" => 900, "activeDeployments" => 60, _ => 30 }, job.GetProperty("intervalSeconds").GetInt32());
        });
    }

    [Fact]
    public async Task With_two_collections_server_wide_jobs_have_one_row_and_other_jobs_one_per_collection()
    {
        var factory = Api("Disabled");
        using var admin = As(factory, "alice", ConnectionApi.Admins);
        await ConnectionApi.CreateAsync(admin, new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = _two,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        using var viewer = As(factory, "victor", ConnectionApi.Viewers);

        var rows = (await StatusAsync(viewer)).EnumerateArray()
            .Select(job => (Job: job.GetProperty("job").GetString()!, Collection: job.GetProperty("collection").GetString()))
            .ToList();

        Assert.Equal([("agents", (string?)null)], rows.Where(row => row.Job == "agents"));
        Assert.Equal([("queue", (string?)null)], rows.Where(row => row.Job == "queue"));
        foreach (var job in rows.Select(row => row.Job).Distinct().Where(job => job is not "agents" and not "queue"))
        {
            Assert.Equal(["Archive", "DefaultCollection"], rows.Where(row => row.Job == job).Select(row => row.Collection).Order());
        }
        Assert.Equal(2 + (11 * 2), rows.Count);
    }

    [Fact]
    public async Task Status_needs_a_signed_in_user()
    {
        var factory = Api("Disabled");
        using var anonymous = factory.CreateClient();

        using var response = await anonymous.GetAsync("/api/collector/status", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task In_process_the_api_collects_agents_in_the_background()
    {
        var factory = Api("InProcess", new OnePoolAdo());
        using var admin = As(factory, "alice", ConnectionApi.Admins);
        var profile = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());

        JsonElement agents = default;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            agents = Assert.Single((await StatusAsync(admin)).EnumerateArray(), job => job.GetProperty("job").GetString() == "agents");
            if (agents.GetProperty("state").GetString() == "ok")
            {
                break;
            }
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        Assert.Equal("ok", agents.GetProperty("state").GetString());
        Assert.Equal(2, agents.GetProperty("itemCount").GetInt32());
        await using var scope = factory.Services.CreateAsyncScope();
        var snapshots = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().AgentSnapshots
            .Where(snapshot => snapshot.ProfileId == profile.Id).CountAsync(TestContext.Current.CancellationToken);
        Assert.True(snapshots >= 2);
        // The agents job is server-wide (F-081): its runs are recorded once, under all collections.
        var runCollections = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().CollectorRuns
            .Where(run => run.ProfileId == profile.Id && run.Job == "agents").Select(run => run.Collection).Distinct()
            .ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal([CollectorRun.AllCollections], runCollections);
    }

    [Theory]
    [InlineData("InProcess", true)]
    [InlineData("Standalone", false)]
    [InlineData("Disabled", false)]
    public void The_api_runs_the_scheduler_only_in_process(string mode, bool runs)
    {
        var factory = Api(mode);

        var hosted = factory.Services.GetServices<IHostedService>();

        Assert.Equal(runs, hosted.OfType<CollectorService>().Any());
    }

    [Fact]
    public async Task An_unknown_mode_stops_startup_with_a_specific_error()
    {
        var error = await StartupProbe.StartAsync(new Dictionary<string, string?> { ["Collector:Mode"] = "Sometimes" });

        var validation = Assert.IsType<Microsoft.Extensions.Options.OptionsValidationException>(error);
        Assert.Contains("Collector:Mode must be InProcess, Standalone, Disabled", validation.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_collector_and_test_connection_share_one_circuit_breaker_per_profile()
    {
        var factory = Api("Disabled", new OnePoolAdo());
        using var admin = As(factory, "alice", ConnectionApi.Admins);
        var created = await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        ConnectionProfile profile;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            profile = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles
                .AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
        }
        var clients = factory.Services.GetRequiredService<AdoClients>();

        using (await admin.PostAsync($"{ConnectionApi.Admin}/{created.Id}/test", null, TestContext.Current.CancellationToken))
        {
        }
        var fromTest = clients.BreakerFor(profile.Id);
        using (factory.Services.GetRequiredService<IAdoClientFactory>().Create(profile))
        {
        }

        Assert.NotNull(fromTest);
        Assert.Same(fromTest, clients.BreakerFor(profile.Id));
    }

    [Fact]
    public async Task A_secret_that_cannot_be_decrypted_fails_the_run_with_a_clear_message()
    {
        var factory = Api("Disabled");
        using var admin = As(factory, "alice", ConnectionApi.Admins);
        await ConnectionApi.CreateAsync(admin, ConnectionApi.NewProfile());
        ConnectionProfile profile;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            profile = await db.ConnectionProfiles.SingleAsync(TestContext.Current.CancellationToken);
            profile.ProtectedSecret = "not-a-protected-value";
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var error = Assert.Throws<AdoException>(() => factory.Services.GetRequiredService<IAdoClientFactory>().Create(profile));

        Assert.Equal(AdoErrorKind.AuthFailed, error.Kind);
        Assert.Contains("enter it again", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Azure DevOps with one pool of two agents.</summary>
    private sealed class OnePoolAdo : IAdoTransportProvider
    {
        public HttpMessageHandler? Create(AdoConnection connection) => new Handler();

        private sealed class Handler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var path = request.RequestUri!.AbsolutePath;
                var body = path.EndsWith("/pools", StringComparison.Ordinal)
                    ? "{\"count\":1,\"value\":[{\"id\":1,\"name\":\"Linux\"}]}"
                    : path.EndsWith("/agents", StringComparison.Ordinal)
                        ? "{\"count\":2,\"value\":[{\"id\":1,\"name\":\"a1\",\"status\":\"online\",\"version\":\"3\"},{\"id\":2,\"name\":\"a2\",\"status\":\"offline\",\"version\":\"3\"}]}"
                        : "{\"count\":1,\"value\":[{\"id\":\"6f1b2c4a-0e1d-4a5b-9c8d-7e6f5a4b3c2d\",\"name\":\"Platform\"}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
            }
        }
    }
}
