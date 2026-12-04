using System.Globalization;
using System.Net;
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

/// <summary>
/// F-088 criteria 1 and 2: the active deployments job keeps, per project, the deployments not finished yet: classic
/// release deployments in progress or waiting, and YAML environment records without a finish time.
/// </summary>
public sealed class ActiveDeploymentsJobTests
{
    private const string Pat = "example-pat-for-active-deployment-tests";
    private const string Collection = "DefaultCollection";

    /// <summary>Serves Deployments - List by deploymentStatus and the newest records per environment id; records each request.</summary>
    private sealed class Server
    {
        public List<string> Requests { get; } = [];

        public Dictionary<string, Func<string, HttpResponseMessage>> Releases { get; } = [];

        public Dictionary<(string Project, int Environment), Func<HttpResponseMessage>> Records { get; } = [];

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            // Recorded from the collection on, without the base URL's path.
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            path = path[path.IndexOf("/" + Collection + "/", StringComparison.Ordinal)..];
            var query = Uri.UnescapeDataString(uri.Query);
            lock (Requests)
            {
                Requests.Add(path + query);
            }
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var project = parts[1];
            HttpResponseMessage response;
            if (path.EndsWith("/release/deployments", StringComparison.Ordinal))
            {
                var status = query.Split('&', '?').First(part => part.StartsWith("deploymentStatus=", StringComparison.Ordinal))["deploymentStatus=".Length..];
                response = Releases.TryGetValue(project, out var release) ? release(status) : FakeAdo.Json(List());
            }
            else
            {
                var environment = int.Parse(parts[^2], CultureInfo.InvariantCulture);
                response = Records.TryGetValue((project, environment), out var records) ? records() : FakeAdo.Json(List());
            }
            return Task.FromResult(response);
        });
    }

    private static string List(params string[] items) => $"{{\"count\":{items.Length},\"value\":[{string.Join(',', items)}]}}";

    private static string Iso(DateTimeOffset time) => time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static string Release(int id, int stage, string stageName, string status, string operation, DateTimeOffset queued, DateTimeOffset? started = null,
        DateTimeOffset? completed = null) =>
        $"{{\"id\":{id},\"definitionEnvironmentId\":{stage},\"deploymentStatus\":\"{status}\",\"operationStatus\":\"{operation}\"," +
        $"\"releaseDefinition\":{{\"id\":7,\"name\":\"Payments Release\"}},\"releaseEnvironment\":{{\"id\":{id},\"name\":\"{stageName}\"}}," +
        $"\"release\":{{\"id\":30,\"name\":\"Release-30\"}},\"queuedOn\":\"{Iso(queued)}\"" +
        (started is { } s ? $",\"startedOn\":\"{Iso(s)}\"" : "") + (completed is { } c ? $",\"completedOn\":\"{Iso(c)}\"" : "") + "}";

    private static string Record(long id, int environment, DateTimeOffset queued, DateTimeOffset? started = null, DateTimeOffset? finished = null,
        string pipeline = "Payments deploy") =>
        $"{{\"id\":{id},\"environmentId\":{environment},\"definition\":{{\"id\":12,\"name\":\"{pipeline}\"}},\"stageName\":\"Deploy\",\"queueTime\":\"{Iso(queued)}\"" +
        (started is { } s ? $",\"startTime\":\"{Iso(s)}\"" : "") +
        (finished is { } f ? $",\"finishTime\":\"{Iso(f)}\",\"result\":\"succeeded\"" : "") + "}";

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings, services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, ActiveDeploymentsJob>();
        });

    /// <summary>
    /// What the environments job knows: a classic stage scan per release project, and per YAML environment a scan with,
    /// when <c>deployedDaysAgo</c> is given, one stored deployment that finished that many days ago.
    /// </summary>
    private static async Task SeedAsync(CollectorHarness harness, Guid profile, string[] releaseProjects,
        params (string Project, int Environment, string Name, double? DeployedDaysAgo)[] environments)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        var now = harness.Clock.GetUtcNow();
        foreach (var (project, index) in releaseProjects.Select((project, index) => (project, index)))
        {
            db.EnvironmentScans.Add(new EnvironmentScan
            {
                ProfileId = profile,
                Collection = Collection,
                Project = project,
                Kind = EnvironmentKinds.Release,
                EnvironmentId = 1001 + (index * 100),
                Environment = "Production",
                Rank = 1,
                ReleasePipelineId = 7,
                ReleasePipeline = "Payments Release",
            });
        }
        foreach (var (project, environment, name, days) in environments)
        {
            db.EnvironmentScans.Add(new EnvironmentScan
            {
                ProfileId = profile,
                Collection = Collection,
                Project = project,
                Kind = EnvironmentKinds.Yaml,
                EnvironmentId = environment,
                Environment = name,
            });
            if (days is { } ago)
            {
                db.EnvironmentDeployments.Add(new EnvironmentDeployment
                {
                    ProfileId = profile,
                    Collection = Collection,
                    Project = project,
                    Kind = EnvironmentKinds.Yaml,
                    EnvironmentId = environment,
                    Environment = name,
                    RecordId = environment * 1000L,
                    Pipeline = "Payments deploy",
                    Result = "succeeded",
                    FinishTime = now.AddDays(-ago),
                });
            }
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<(List<ActiveDeployment> Rows, List<ActiveDeploymentScan> Scans)> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        return (await db.ActiveDeployments.AsNoTracking().OrderBy(row => row.Project).ThenBy(row => row.RecordId).ToListAsync(TestContext.Current.CancellationToken),
            await db.ActiveDeploymentScans.AsNoTracking().OrderBy(scan => scan.Project).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Keeps_classic_release_deployments_in_progress_and_waiting_with_their_stage_release_and_operation_status()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Releases");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, ["Payments"]);
        var server = new Server();
        server.Releases["Payments"] = status => FakeAdo.Json(status == "inProgress"
            ? List(Release(80, 1001, "Production", "inProgress", "phaseInProgress", t.AddMinutes(-12), t.AddMinutes(-10)),
                // Finished between the two reads: not kept.
                Release(79, 1001, "Production", "inProgress", "phaseSucceeded", t.AddMinutes(-40), t.AddMinutes(-30), t.AddMinutes(-1)))
            : List(Release(81, 1002, "Test", "notDeployed", "QueuedForAgent", t.AddMinutes(-3)),
                Release(82, 1003, "Staging", "notDeployed", "pending", t.AddMinutes(-20)),
                Release(83, 1001, "Production", "notDeployed", "rejected", t.AddHours(-2)),
                Release(84, 1001, "Production", "notDeployed", "canceled", t.AddHours(-3))));
        harness.Clients.Serve("Releases", server.Handler);

        await harness.TickAsync();
        var (rows, scans) = await StoredAsync(harness);

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal((CollectorRun.Succeeded, 3), (run.Outcome, run.ItemCount));
        Assert.Equal(
            [(80L, "Production", "inProgress", "phaseInProgress", t.AddMinutes(-10)), (81L, "Test", "waiting", "QueuedForAgent", (DateTimeOffset?)null),
                (82L, "Staging", "waiting", "pending", null)],
            rows.Select(row => (row.RecordId, row.Environment, row.State, row.OperationStatus, row.StartTime)));
        var running = rows[0];
        Assert.Equal((profile.Id, Collection, "Payments", EnvironmentKinds.Release, 1001, 7, "Payments Release", "Release-30", t.AddMinutes(-12), t),
            (running.ProfileId, running.Collection, running.Project, running.Kind, running.EnvironmentId, running.PipelineId, running.Pipeline, running.ReleaseName,
            running.QueueTime, running.CapturedAt));
        Assert.Equal([("Payments", t, (DateTimeOffset?)t)], scans.Select(scan => (scan.Project, scan.TriedAt, scan.ReadAt)));
        Assert.Equal(2, server.Requests.Count);
        Assert.Contains(server.Requests, request => request.Contains("deploymentStatus=inProgress", StringComparison.Ordinal)
            && !request.Contains("minModifiedTime", StringComparison.Ordinal));
        Assert.Contains(server.Requests, request => request.Contains("deploymentStatus=notDeployed", StringComparison.Ordinal)
            && request.Contains($"minModifiedTime={Iso(t.AddDays(-1))}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reads_the_newest_records_of_environments_deployed_to_in_the_last_30_days_and_keeps_those_not_finished()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Yaml");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, [],
            ("Platform", 4, "Production", 2), ("Platform", 5, "Dev", 29.9), ("Platform", 6, "Old", 31), ("Platform", 7, "Never", null));
        var server = new Server();
        server.Records[("Platform", 4)] = () => FakeAdo.Json(List(
            Record(4003, 4, t.AddMinutes(-5), t.AddMinutes(-4), pipeline: new string('P', 300)),
            Record(4002, 4, t.AddMinutes(-2)),
            Record(4001, 4, t.AddHours(-1), t.AddMinutes(-58), t.AddMinutes(-50))));
        server.Records[("Platform", 5)] = () => FakeAdo.Json(List(Record(5001, 5, t.AddHours(-1), t.AddMinutes(-58), t.AddMinutes(-50))));
        harness.Clients.Serve("Yaml", server.Handler);

        await harness.TickAsync();
        var (rows, _) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(["/DefaultCollection/Platform/_apis/distributedtask/environments/4/environmentdeploymentrecords?top=25",
                "/DefaultCollection/Platform/_apis/distributedtask/environments/5/environmentdeploymentrecords?top=25"],
            server.Requests.Select(request => request.Split("&api-version")[0]).Order(StringComparer.Ordinal));
        Assert.Equal([(4002L, "waiting", (DateTimeOffset?)null), (4003L, "inProgress", t.AddMinutes(-4))],
            rows.Select(row => (row.RecordId, row.State, row.StartTime)));
        Assert.All(rows, row => Assert.Equal((EnvironmentKinds.Yaml, 4, "Production", (string?)null, (string?)null),
            (row.Kind, row.EnvironmentId, row.Environment, row.ReleaseName, row.OperationStatus)));
        Assert.Equal(new string('P', 256), rows[1].Pipeline);
    }

    [Fact]
    public async Task Each_run_replaces_a_projects_snapshot_and_one_with_nothing_unfinished_is_emptied()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Yaml");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, [], ("Platform", 4, "Production", 1));
        var server = new Server();
        var running = true;
        server.Records[("Platform", 4)] = () => FakeAdo.Json(running
            ? List(Record(4002, 4, t.AddMinutes(-2), t.AddMinutes(-1)))
            : List(Record(4002, 4, t.AddMinutes(-2), t.AddMinutes(-1), t.AddMinutes(1))));
        harness.Clients.Serve("Yaml", server.Handler);

        await harness.TickAsync();
        Assert.Single((await StoredAsync(harness)).Rows);

        running = false;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var (rows, scans) = await StoredAsync(harness);

        Assert.Empty(rows);
        Assert.Equal(t.AddMinutes(1), Assert.Single(scans).ReadAt);
    }

    [Fact]
    public async Task A_project_whose_read_fails_keeps_its_rows_and_capture_time_and_the_run_goes_on()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Mixed");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, [], ("Alpha", 4, "Production", 1), ("Alpha", 5, "Dev", 1), ("Beta", 6, "Production", 1));
        var server = new Server();
        var failing = false;
        server.Records[("Alpha", 4)] = () => FakeAdo.Json(List(Record(4002, 4, t.AddMinutes(-2), t.AddMinutes(-1))));
        server.Records[("Alpha", 5)] = () => failing ? FakeAdo.Json("{}", HttpStatusCode.InternalServerError) : FakeAdo.Json(List());
        server.Records[("Beta", 6)] = () => FakeAdo.Json(List(Record(6002, 6, t.AddMinutes(-2), t.AddMinutes(-1))));
        harness.Clients.Serve("Mixed", server.Handler);
        await harness.TickAsync();

        failing = true;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var (rows, scans) = await StoredAsync(harness);

        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.Equal([("Alpha", 4002L, t), ("Beta", 6002L, t.AddMinutes(1))], rows.Select(row => (row.Project, row.RecordId, row.CapturedAt)));
        Assert.Equal([("Alpha", t.AddMinutes(1), (DateTimeOffset?)t), ("Beta", t.AddMinutes(1), t.AddMinutes(1))],
            scans.Select(scan => (scan.Project, scan.TriedAt, scan.ReadAt)));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task An_environment_or_release_read_that_is_gone_or_not_permitted_counts_as_nothing_unfinished(HttpStatusCode status)
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Gone");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, ["Platform"], ("Platform", 4, "Production", 1), ("Platform", 5, "Dev", 1));
        var server = new Server();
        server.Releases["Platform"] = _ => FakeAdo.Json("{\"message\":\"no\"}", status);
        server.Records[("Platform", 4)] = () => FakeAdo.Json("{\"message\":\"no\"}", status);
        server.Records[("Platform", 5)] = () => FakeAdo.Json(List(Record(5002, 5, t.AddMinutes(-2), t.AddMinutes(-1))));
        harness.Clients.Serve("Gone", server.Handler);

        await harness.TickAsync();
        var (rows, scans) = await StoredAsync(harness);

        Assert.Equal(5002L, Assert.Single(rows).RecordId);
        Assert.Equal(t, Assert.Single(scans).ReadAt);
    }

    [Fact]
    public async Task Reads_at_most_MaxReadsPerRun_least_recently_tried_projects_first_and_never_stops_inside_a_project()
    {
        await using var harness = await StartAsync(new() { ["Collector:Jobs:ActiveDeployments:MaxReadsPerRun"] = "10" });
        var profile = await harness.AddProfileAsync("Many");
        // Each project costs 4 reads: classic releases (2) and two environments.
        var projects = Enumerable.Range(1, 5).Select(n => $"P{n}").ToArray();
        await SeedAsync(harness, profile.Id, projects,
            [.. projects.SelectMany((project, n) => new[] { (project, (n * 10) + 1, "Dev", (double?)1), (project, (n * 10) + 2, "Production", (double?)1) })]);
        var server = new Server();
        harness.Clients.Serve("Many", server.Handler);
        string Project(string request) => request.Split('/')[2];

        await harness.TickAsync();
        var first = server.Requests.Select(Project).ToList();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var second = server.Requests.Skip(first.Count).Select(Project).ToList();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var third = server.Requests.Skip(first.Count + second.Count).Select(Project).ToList();

        Assert.Equal((8, 8), (first.Count, second.Count));
        Assert.Equal(["P1", "P2"], first.Distinct().Order());
        Assert.Equal(["P3", "P4"], second.Distinct().Order());
        Assert.Equal(["P1", "P5"], third.Distinct().Order());
        Assert.All(first.Concat(second).Concat(third).GroupBy(project => project), group => Assert.Equal(0, group.Count() % 4));
    }

    [Fact]
    public async Task A_project_needing_more_than_MaxReadsPerRun_is_read_whole_when_it_is_first_in_line()
    {
        await using var harness = await StartAsync(new() { ["Collector:Jobs:ActiveDeployments:MaxReadsPerRun"] = "10" });
        var profile = await harness.AddProfileAsync("Big");
        await SeedAsync(harness, profile.Id, ["Big", "Small"],
            [.. Enumerable.Range(1, 11).Select(n => ("Big", n, $"Env {n}", (double?)1)), ("Small", 100, "Dev", 1)]);
        var server = new Server();
        harness.Clients.Serve("Big", server.Handler);

        await harness.TickAsync();

        Assert.Equal(13, server.Requests.Count);
        Assert.All(server.Requests, request => Assert.Contains("/Big/", request, StringComparison.Ordinal));
        Assert.Equal(["Big"], (await StoredAsync(harness)).Scans.Select(scan => scan.Project));
    }

    [Fact]
    public async Task A_run_stops_before_a_project_once_out_of_time_and_succeeds()
    {
        await using var harness = await StartAsync(new() { ["Collector:RunTimeoutSeconds"] = "6" });
        var profile = await harness.AddProfileAsync("Slow");
        await SeedAsync(harness, profile.Id, [], [.. Enumerable.Range(1, 30).Select(n => ($"P{n:00}", n, "Production", (double?)1))]);
        var server = new Server();
        var handler = server.Handler();
        // Each read takes 600 ms of the job's time (played by the clock): the job stops starting projects at 4.5 seconds.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            harness.Clock.Elapse(TimeSpan.FromMilliseconds(600));
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange(server.Requests.Count, 1, 8);
        Assert.Equal(server.Requests.Count, (await StoredAsync(harness)).Scans.Count);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_builds_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoBuilds", null, new ProbeArea { Area = "build", Status = status });

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Skipped, Assert.Single(await harness.RunsAsync()).Outcome);
    }

    [Fact]
    public async Task Is_registered_with_its_defaults_and_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:ActiveDeployments:IntervalSeconds"] = "120",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "activeDeployments");
        var defaults = new CollectorOptions().Jobs.ActiveDeployments;

        Assert.Equal((true, 60, 200), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxReadsPerRun));
        Assert.Equal(120, job.Settings.IntervalSeconds);
    }

    [Theory]
    [InlineData("IntervalSeconds", 9)]
    [InlineData("IntervalSeconds", 3601)]
    [InlineData("MaxReadsPerRun", 9)]
    public void Refuses_settings_out_of_range(string setting, int value)
    {
        var options = new CollectorOptions();
        _ = setting == "IntervalSeconds"
            ? options.Jobs.ActiveDeployments.IntervalSeconds = value
            : options.Jobs.ActiveDeployments.MaxReadsPerRun = value;

        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains($"Collector:Jobs:ActiveDeployments:{setting}", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_projects_after_the_environments_job_found_their_environments_and_release_stages()
    {
        await using var mock = await StartMockAsync();
        await using var harness = await CollectorHarness.StartAsync(configure: services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, EnvironmentsJob>();
            services.AddSingleton<ICollectorJob, ActiveDeploymentsJob>();
        });
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = mock.Url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        var (rows, scans) = await StoredAsync(harness);

        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.NotEmpty(scans);
        Assert.All(scans, scan => Assert.NotNull(scan.ReadAt));
        Assert.All(rows, row =>
        {
            Assert.Contains(row.State, new[] { ActiveDeploymentStates.InProgress, ActiveDeploymentStates.Waiting });
            Assert.Equal(row.State == ActiveDeploymentStates.InProgress, row.StartTime is not null);
        });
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-active-deployment-tests",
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
