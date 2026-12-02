using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Collector;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>F-037 criteria 1, 2, and 6: the Overview's flow, KPIs, health checks, and System layer chips.</summary>
[Trait("Category", "Integration")]
public sealed class OverviewEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _one = ["DefaultCollection"];
    private static readonly string[] _two = ["DefaultCollection", "Archive"];
    private static readonly string[] _stages = ["queue", "agents", "running", "results"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private int _next;

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(string[]? collections = null)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections ?? _one,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private async Task StoreAsync(params object[] rows)
    {
        await using var scope = _api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        foreach (var row in rows)
        {
            db.Add(row);
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private AgentSnapshot Agent(Guid profile, int pool, string poolName, string status, bool busy) => new()
    {
        ProfileId = profile,
        PoolId = pool,
        PoolName = poolName,
        AgentId = ++_next,
        AgentName = $"agent-{_next}",
        Status = status,
        Enabled = true,
        Busy = busy,
        Version = "3.230.0",
        CapturedAt = _now.AddMinutes(-1),
    };

    private static QueueSnapshot Queue(Guid profile, int pool, string poolName, int queued) => new()
    {
        ProfileId = profile,
        PoolId = pool,
        PoolName = poolName,
        Queued = queued,
        Running = 0,
        CapturedAt = _now.AddMinutes(-2),
    };

    private JobWait Wait(Guid profile, double minutesAgo, double seconds) => new()
    {
        ProfileId = profile,
        PoolId = 1,
        RequestId = ++_next,
        QueuedAt = _now.AddMinutes(-minutesAgo).AddSeconds(-seconds),
        AssignedAt = _now.AddMinutes(-minutesAgo),
        WaitSeconds = seconds,
    };

    private CompletedBuild Run(Guid profile, double minutesAgo, string result, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        ProjectName = "Platform",
        BuildId = ++_next,
        DefinitionId = 7,
        DefinitionName = "CI",
        BuildNumber = $"2026.{_next}",
        StartTime = _now.AddMinutes(-minutesAgo - 10),
        FinishTime = _now.AddMinutes(-minutesAgo),
        Result = result,
    };

    private static BuildsCapture Capture(Guid profile, int running, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        CapturedAt = _now.AddMinutes(-3),
        Running = running,
    };

    private static CollectorRun JobRun(Guid profile, string job, string outcome, string collection = "DefaultCollection") => new()
    {
        ProfileId = profile,
        Collection = collection,
        Job = job,
        StartedAt = _now.AddSeconds(-20),
        FinishedAt = _now.AddSeconds(-10),
        Outcome = outcome,
        Error = outcome == CollectorRun.Skipped ? "Pipelines are not permitted for this account." : null,
    };

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static JsonElement Check(JsonElement body, string id) =>
        body.GetProperty("checks").EnumerateArray().Single(check => check.GetProperty("id").GetString() == id);

    private async Task<Guid> BusyProfileAsync()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Agent(profile, 1, "Linux", "online", busy: true), Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 1, "Linux", "offline", busy: false),
            Agent(profile, 2, "Windows", "online", busy: true),
            Queue(profile, 1, "Linux", 2), Queue(profile, 2, "Windows", 1), Queue(profile, 3, "Mac", 0),
            Wait(profile, 10, 60), Wait(profile, 20, 120), Wait(profile, 30, 600), Wait(profile, 120, 3000),
            Capture(profile, 4),
            Run(profile, 5, "succeeded"), Run(profile, 15, "succeeded"), Run(profile, 25, "failed"), Run(profile, 35, "partiallySucceeded"), Run(profile, 45, "canceled"),
            Run(profile, 90, "failed"), Run(profile, 180, "failed"), Run(profile, 190, "succeeded"), Run(profile, 200, "succeeded"), Run(profile, 210, "succeeded"),
            Run(profile, 60 * 30, "succeeded"));
        return profile;
    }

    [Fact]
    public async Task The_flow_counts_the_queue_agents_running_pipelines_and_results_with_their_times()
    {
        var profile = await BusyProfileAsync();
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        var queue = body.GetProperty("queue");
        // Nearest-rank p95 of the last hour's waits 60, 120, and 600 s; the one two hours ago is left out.
        Assert.Equal(("ready", 3, 600.0, _now.AddMinutes(-2)), (queue.GetProperty("status").GetString(), queue.GetProperty("queued").GetInt32(),
            queue.GetProperty("p95WaitSeconds").GetDouble(), queue.GetProperty("asOf").GetDateTimeOffset()));
        var agents = body.GetProperty("agents");
        Assert.Equal((3, 2, 1, 1, _now.AddMinutes(-1)), (agents.GetProperty("online").GetInt32(), agents.GetProperty("busy").GetInt32(),
            agents.GetProperty("idle").GetInt32(), agents.GetProperty("offline").GetInt32(), agents.GetProperty("asOf").GetDateTimeOffset()));
        var running = body.GetProperty("running");
        Assert.Equal((4, _now.AddMinutes(-3)), (running.GetProperty("running").GetInt32(), running.GetProperty("asOf").GetDateTimeOffset()));
        var results = body.GetProperty("results");
        // Last hour: two succeeded, one failed and one partially succeeded (both failures); the canceled run is left out.
        Assert.Equal((2, 2), (results.GetProperty("succeededLastHour").GetInt32(), results.GetProperty("failedLastHour").GetInt32()));
        // Last 24 hours: nine finished runs, four of them failures (the one 90 minutes ago is not in the last hour);
        // the run 30 hours ago is left out.
        Assert.Equal((9, 4, 5 / 9.0), (results.GetProperty("finished24h").GetInt32(), results.GetProperty("failed24h").GetInt32(),
            results.GetProperty("successRate24h").GetDouble()));
        Assert.Equal(_now.AddMinutes(-3), results.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Health_checks_warn_with_their_reasons()
    {
        var profile = await BusyProfileAsync();
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        var idle = Check(body, "idleAgents");
        Assert.Equal(("warning", "1 of 3 pools has an idle agent", "Windows: 0 of 1 agents idle; Mac: no agents"),
            (idle.GetProperty("status").GetString(), idle.GetProperty("value").GetString(), idle.GetProperty("reason").GetString()));
        var wait = Check(body, "waitP95");
        Assert.Equal(("warning", "p95 wait 10.0 min", "p95 wait 10.0 min, over 5 min"),
            (wait.GetProperty("status").GetString(), wait.GetProperty("value").GetString(), wait.GetProperty("reason").GetString()));
        var failed = Check(body, "failedRuns");
        Assert.Equal(("warning", "2 failed runs in the last hour"), (failed.GetProperty("status").GetString(), failed.GetProperty("value").GetString()));
        // No collector run is recorded: the jobs have not run, so that check is unknown, never ok.
        Assert.Equal("unknown", Check(body, "collector").GetProperty("status").GetString());
        Assert.Equal(["idleAgents", "waitP95", "failedRuns", "collector"], body.GetProperty("checks").EnumerateArray().Select(check => check.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Every_check_is_ok_on_a_healthy_platform()
    {
        var profile = await ProfileAsync();
        ICollectorJob[] jobs;
        await using (var scope = _api.Factory.Services.CreateAsyncScope())
        {
            jobs = [.. scope.ServiceProvider.GetServices<ICollectorJob>()];
        }
        // Server-wide jobs (agents, queue) are recorded once for all collections (F-081).
        await StoreAsync([
            Agent(profile, 1, "Linux", "online", busy: false), Queue(profile, 1, "Linux", 0), Wait(profile, 10, 30), Capture(profile, 0),
            Run(profile, 10, "succeeded"),
            .. jobs.Select(job => JobRun(profile, job.Name, CollectorRun.Succeeded, job.ServerWide ? CollectorRun.AllCollections : "DefaultCollection"))]);
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        Assert.All(body.GetProperty("checks").EnumerateArray(), check =>
        {
            Assert.Equal("ok", check.GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, check.GetProperty("reason").ValueKind);
        });
        Assert.Equal($"{jobs.Length} of {jobs.Length} collector jobs ok", Check(body, "collector").GetProperty("value").GetString());
        Assert.Equal("p95 wait 0.5 min", Check(body, "waitP95").GetProperty("value").GetString());
    }

    [Fact]
    public async Task A_failing_job_is_a_warning_and_a_skipped_one_leaves_its_stages_not_available()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Agent(profile, 1, "Linux", "online", busy: false),
            JobRun(profile, "agents", CollectorRun.Failed, CollectorRun.AllCollections), JobRun(profile, "builds", CollectorRun.Skipped),
            JobRun(profile, "queue", CollectorRun.Succeeded, CollectorRun.AllCollections));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        var collector = Check(body, "collector");
        Assert.Equal("warning", collector.GetProperty("status").GetString());
        Assert.Contains("agents is failing", collector.GetProperty("reason").GetString(), StringComparison.Ordinal);
        // queue ok and builds skipped (it does not apply to this account) count as fine; agents failing and the rest not run do not.
        Assert.StartsWith("2 of ", collector.GetProperty("value").GetString(), StringComparison.Ordinal);
        Assert.Equal(("notAvailable", "notAvailable", "notCollected", "ready"), (body.GetProperty("running").GetProperty("status").GetString(),
            body.GetProperty("results").GetProperty("status").GetString(), body.GetProperty("queue").GetProperty("status").GetString(),
            body.GetProperty("agents").GetProperty("status").GetString()));
        Assert.Equal("unknown", Check(body, "failedRuns").GetProperty("status").GetString());
    }

    [Fact]
    public async Task With_nothing_collected_every_stage_is_not_collected_and_every_check_unknown()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        Assert.All(_stages, stage =>
        {
            Assert.Equal("notCollected", body.GetProperty(stage).GetProperty("status").GetString());
            Assert.Equal(JsonValueKind.Null, body.GetProperty(stage).GetProperty("asOf").ValueKind);
        });
        Assert.All(body.GetProperty("checks").EnumerateArray(), check => Assert.Equal("unknown", check.GetProperty("status").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("results").GetProperty("successRate24h").ValueKind);
        Assert.Equal(("unknown", JsonValueKind.Null), (body.GetProperty("platform").GetProperty("status").GetString(),
            body.GetProperty("openPullRequests").GetProperty("value").ValueKind));
        Assert.False(body.GetProperty("changeFailureRate").GetProperty("setUp").GetBoolean());
    }

    [Fact]
    public async Task The_chips_show_platform_status_production_deployments_change_failure_rate_and_open_pull_requests()
    {
        var profile = await ProfileAsync();
        EnvironmentDeployment Deployment(string environment, double daysAgo, string result = "succeeded", string kind = EnvironmentKinds.Yaml) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            Project = "Payments",
            Kind = kind,
            EnvironmentId = environment.Length,
            Environment = environment,
            RecordId = ++_next,
            Pipeline = "Deploy",
            Result = result,
            FinishTime = _now.AddDays(-daysAgo),
        };
        PullRequestRecord PullRequest(string status) => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            PullRequestId = ++_next,
            Project = "Payments",
            Repository = "api",
            TargetBranch = "refs/heads/main",
            Status = status,
            Title = "Change",
            MergeStatus = "succeeded",
            CreatedDate = _now.AddDays(-1),
            ClosedDate = status == "active" ? null : _now.AddHours(-2),
            SeenAt = _now.AddMinutes(-4),
        };
        await StoreAsync(
            new PlatformCheck { ProfileId = profile, Collection = "DefaultCollection", CheckedAt = _now.AddMinutes(-1), Outcome = "success", DurationMilliseconds = 90 },
            new EnvironmentScan { ProfileId = profile, Collection = "DefaultCollection", Project = "Payments", EnvironmentId = 4, Environment = "Prod", ReadAt = _now.AddMinutes(-6) },
            Deployment("Prod", 1), Deployment("Production-EU", 2, "failed"), Deployment("PROD", 3, "succeeded", EnvironmentKinds.Release),
            Deployment("Prod", 1, "canceled"), Deployment("Prod", 9), Deployment("Dev", 1), Deployment("PreProd", 1),
            PullRequest("active"), PullRequest("active"), PullRequest("completed"),
            new PullRequestScan { ProfileId = profile, Collection = "DefaultCollection", Project = "Payments", ClosedReadThrough = _now.AddDays(-30), ReadAt = _now.AddMinutes(-4) },
            new DeploymentPipeline { ProfileId = profile, Collection = "DefaultCollection", Project = "Platform", DefinitionId = 7, DefinitionName = "CI" },
            Run(profile, 60 * 24 * 2, "succeeded"), Run(profile, 60 * 24 * 3, "failed"), Run(profile, 60 * 24 * 4, "succeeded"), Run(profile, 60 * 24 * 5, "succeeded"),
            Capture(profile, 0));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");

        Assert.Equal("up", body.GetProperty("platform").GetProperty("status").GetString());
        var production = body.GetProperty("productionDeployments");
        // Prod, Production-EU, and the classic PROD stage in the last 7 days; not the canceled one, the one 9 days ago, Dev, or PreProd.
        Assert.Equal((3, _now.AddMinutes(-6)), (production.GetProperty("value").GetInt32(), production.GetProperty("asOf").GetDateTimeOffset()));
        var rate = body.GetProperty("changeFailureRate");
        Assert.Equal((true, 0.25), (rate.GetProperty("setUp").GetBoolean(), rate.GetProperty("rate").GetDouble()));
        var open = body.GetProperty("openPullRequests");
        Assert.Equal((2, _now.AddMinutes(-4)), (open.GetProperty("value").GetInt32(), open.GetProperty("asOf").GetDateTimeOffset()));
    }

    [Fact]
    public async Task The_collection_filter_keeps_to_one_collection_and_freshness_follows_each_collection()
    {
        var profile = await ProfileAsync(_two);
        // Agents are stored once per connection (F-081): both collections see the same two online agents.
        await StoreAsync(
            Agent(profile, 1, "Linux", "online", busy: true), Agent(profile, 1, "Linux", "online", busy: false),
            Capture(profile, 2), Capture(profile, 5, "Archive"),
            Run(profile, 5, "failed"), Run(profile, 5, "succeeded", "Archive"),
            JobRun(profile, "builds", CollectorRun.Failed));
        using var viewer = Viewer();

        var all = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}");
        var archive = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}&collection=Archive");

        Assert.Equal((7, 2, 1), (all.GetProperty("running").GetProperty("running").GetInt32(), all.GetProperty("agents").GetProperty("online").GetInt32(),
            all.GetProperty("results").GetProperty("failedLastHour").GetInt32()));
        Assert.Equal((5, 2, 0), (archive.GetProperty("running").GetProperty("running").GetInt32(), archive.GetProperty("agents").GetProperty("online").GetInt32(),
            archive.GetProperty("results").GetProperty("failedLastHour").GetInt32()));
        Assert.Equal(["DefaultCollection", "Archive"], all.GetProperty("freshness").EnumerateArray().Select(entry => entry.GetProperty("collection").GetString()));
        // The failing job is DefaultCollection's: Archive's collector check does not warn about it.
        Assert.Equal("warning", Check(all, "collector").GetProperty("status").GetString());
        Assert.NotEqual("warning", Check(archive, "collector").GetProperty("status").GetString());
        Assert.Equal(["Archive"], archive.GetProperty("freshness").EnumerateArray().Select(entry => entry.GetProperty("collection").GetString()));
    }

    [Fact]
    public async Task With_two_collections_the_agent_and_queue_figures_count_each_pool_and_agent_once_whatever_the_filter()
    {
        var profile = await ProfileAsync(_two);
        await StoreAsync(
            Agent(profile, 1, "Linux", "online", busy: true), Agent(profile, 1, "Linux", "online", busy: false), Agent(profile, 1, "Linux", "offline", busy: false),
            Agent(profile, 2, "Windows", "online", busy: true),
            Queue(profile, 1, "Linux", 2), Queue(profile, 2, "Windows", 1),
            JobRun(profile, "agents", CollectorRun.Failed, CollectorRun.AllCollections));
        using var viewer = Viewer();

        foreach (var filter in new[] { "", "&collection=DefaultCollection", "&collection=Archive" })
        {
            var body = await GetAsync(viewer, $"/api/ops/overview?connectionId={profile}{filter}");

            var agents = body.GetProperty("agents");
            Assert.Equal((3, 2, 1, 1), (agents.GetProperty("online").GetInt32(), agents.GetProperty("busy").GetInt32(),
                agents.GetProperty("idle").GetInt32(), agents.GetProperty("offline").GetInt32()));
            Assert.Equal(3, body.GetProperty("queue").GetProperty("queued").GetInt32());
            Assert.Equal("1 of 2 pools has an idle agent", Check(body, "idleAgents").GetProperty("value").GetString());
            // The agents job is server-wide: its failure counts for whichever collection the page shows.
            Assert.Contains("agents is failing", Check(body, "collector").GetProperty("reason").GetString(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_unknown_connection_is_404_an_unknown_collection_a_field_error_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/ops/overview?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var collection = await viewer.GetAsync($"/api/ops/overview?connectionId={profile}&collection=Nope", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/ops/overview?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/ops/overview?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, collection.StatusCode);
        Assert.Contains("\"collection\"", await TestApi.BodyAsync(collection), StringComparison.Ordinal);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
