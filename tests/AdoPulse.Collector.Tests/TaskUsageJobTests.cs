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

/// <summary>F-085 criterion 1: the task usage job reads each pipeline's latest run's timeline and keeps the tasks it used.</summary>
public sealed class TaskUsageJobTests
{
    private const string Pat = "example-pat-for-task-usage-tests";
    private static readonly Guid _nuGet = Guid.Parse("a0f00001-0000-4000-8000-000000000001");
    private static readonly Guid _dotNet = Guid.Parse("a0f00002-0000-4000-8000-000000000002");
    private static readonly Guid _vsTest = Guid.Parse("a0f00003-0000-4000-8000-000000000003");

    private static string Task(int n, Guid? task, string name = "Step", string version = "2.247.1", string type = "Task") =>
        $"{{\"id\":\"00000000-0000-0000-0000-{n:000000000000}\",\"type\":\"{type}\",\"name\":\"{name}\",\"order\":{n},\"state\":\"completed\"" +
        (task is null ? "" : $",\"task\":{{\"id\":\"{task}\",\"name\":\"{name}\",\"version\":\"{version}\"}}") + "}";

    private static string Timeline(params string[] records) => $"{{\"id\":\"{Guid.NewGuid()}\",\"records\":[{string.Join(',', records)}]}}";

    /// <summary>Serves a timeline per build id from the function and records which builds were read.</summary>
    private sealed class Server(Func<int, HttpResponseMessage> timeline)
    {
        public List<int> Read { get; } = [];

        public FakeAdo Handler() => new((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            var id = int.Parse(path.Split('/')[^2], CultureInfo.InvariantCulture);
            lock (Read)
            {
                Read.Add(id);
            }
            return System.Threading.Tasks.Task.FromResult(timeline(id));
        });
    }

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings, services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, TaskUsageJob>();
        });

    private static async Task SeedAsync(CollectorHarness harness, Guid profile, params (int Definition, int Build, DateTimeOffset Finish, string Result)[] builds)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.CompletedBuilds.AddRange(builds.Select(build => new CompletedBuild
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            ProjectName = "Platform",
            BuildId = build.Build,
            DefinitionId = build.Definition,
            DefinitionName = $"Pipeline {build.Definition}",
            BuildNumber = $"20261116.{build.Build}",
            FinishTime = build.Finish,
            Result = build.Result,
        }));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<(List<TaskUsage> Usages, List<TaskUsageRead> Reads)> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        return (await db.TaskUsages.AsNoTracking().OrderBy(u => u.DefinitionId).ThenBy(u => u.TaskName).ThenBy(u => u.TaskVersion).ToListAsync(TestContext.Current.CancellationToken),
            await db.TaskUsageReads.AsNoTracking().OrderBy(r => r.DefinitionId).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Reads_each_pipelines_latest_successful_run_else_its_latest_failed_one_and_keeps_its_distinct_tasks()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Tasks");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id,
            // Pipeline 7: a successful run is read even though a failed and a canceled one came later.
            (7, 40, t.AddHours(-3), "succeeded"), (7, 41, t.AddHours(-2), "failed"), (7, 42, t.AddHours(-1), "canceled"),
            (8, 50, t.AddHours(-5), "partiallySucceeded"),
            // Pipeline 9 never succeeded: its latest failed run is read, never the canceled one.
            (9, 60, t.AddHours(-4), "failed"), (9, 61, t.AddHours(-3), "failed"), (9, 62, t.AddHours(-1), "canceled"));
        var server = new Server(build => FakeAdo.Json(build switch
        {
            // Two jobs both restore with NuGet 2; one step is DotNetCoreCLI at two versions; Checkout and a Job carry no task.
            40 => Timeline(Task(1, null, "Checkout"), Task(2, _nuGet, "NuGetCommand"), Task(3, _nuGet, "NuGetCommand"),
                Task(4, _dotNet, "DotNetCoreCLI", "2.247.1"), Task(5, _dotNet, "DotNetCoreCLI", "1.238.0"), Task(6, null, "Linux", type: "Job")),
            50 => Timeline(Task(1, _vsTest, new string('V', 300))),
            _ => Timeline(),
        }));
        harness.Clients.Serve("Tasks", server.Handler);

        await harness.TickAsync();
        var (usages, reads) = await StoredAsync(harness);

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal((CollectorRun.Succeeded, 3), (run.Outcome, run.ItemCount));
        Assert.Equal([40, 50, 61], server.Read.Order());
        Assert.Equal(
            [(7, "DotNetCoreCLI", "1.238.0"), (7, "DotNetCoreCLI", "2.247.1"), (7, "NuGetCommand", "2.247.1"), (8, new string('V', 256), "2.247.1")],
            usages.Select(u => (u.DefinitionId, u.TaskName, u.TaskVersion)));
        var nuGet = usages.Single(u => u.TaskName == "NuGetCommand");
        Assert.Equal((profile.Id, "DefaultCollection", "Platform", "Pipeline 7", _nuGet, 40, "20261116.40", t.AddHours(-3)),
            (nuGet.ProfileId, nuGet.Collection, nuGet.Project, nuGet.DefinitionName, nuGet.TaskId, nuGet.BuildId, nuGet.BuildNumber, nuGet.FinishTime));
        Assert.Equal([(7, 40, t), (8, 50, t), (9, 61, t)], reads.Select(r => (r.DefinitionId, r.BuildId, r.ReadAt)));
    }

    [Fact]
    public async Task Reads_a_pipeline_again_only_after_a_newer_run_and_MinHoursBetweenReads_then_replaces_its_rows()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Tasks");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, (7, 41, t.AddHours(-2), "succeeded"), (8, 50, t.AddHours(-2), "succeeded"));
        var server = new Server(build => FakeAdo.Json(build == 43
            ? Timeline(Task(1, _vsTest, "VSTest"))
            : Timeline(Task(1, _nuGet, "NuGetCommand"), Task(2, _dotNet, "DotNetCoreCLI"))));
        harness.Clients.Serve("Tasks", server.Handler);
        await harness.TickAsync();

        // A newer run of pipeline 7, but its last read was only 15 minutes ago; a newer failed run of pipeline 8 never
        // replaces its successful one.
        await SeedAsync(harness, profile.Id, (7, 43, t.AddMinutes(10), "succeeded"), (8, 51, t.AddMinutes(10), "failed"));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal([41, 50], server.Read.Order());

        harness.Clock.Advance(TimeSpan.FromHours(6));
        await harness.TickAsync();
        var (usages, reads) = await StoredAsync(harness);

        // Only pipeline 7 had a newer run; its rows are now all from run 43.
        Assert.Equal([41, 43, 50], server.Read.Order());
        Assert.Equal([(7, "VSTest", 43)], usages.Where(u => u.DefinitionId == 7).Select(u => (u.DefinitionId, u.TaskName, u.BuildId)));
        Assert.Equal(2, usages.Count(u => u.DefinitionId == 8));
        Assert.Equal(43, reads.Single(r => r.DefinitionId == 7).BuildId);
        Assert.All(await harness.RunsAsync(), r => Assert.Equal(CollectorRun.Succeeded, r.Outcome));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_timeline_that_is_gone_or_not_permitted_counts_as_read_and_keeps_the_earlier_rows(HttpStatusCode status)
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Tasks");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, (7, 41, t.AddHours(-2), "succeeded"));
        var server = new Server(build => build == 41
            ? FakeAdo.Json(Timeline(Task(1, _nuGet, "NuGetCommand")))
            : FakeAdo.Json("{\"message\":\"no\"}", status));
        harness.Clients.Serve("Tasks", server.Handler);
        await harness.TickAsync();

        await SeedAsync(harness, profile.Id, (7, 43, t.AddMinutes(10), "succeeded"));
        harness.Clock.Advance(TimeSpan.FromHours(6));
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromHours(6));
        await harness.TickAsync();
        var (usages, reads) = await StoredAsync(harness);

        Assert.Equal([41, 43], server.Read);
        Assert.Equal([(41, "NuGetCommand")], usages.Select(u => (u.BuildId, u.TaskName)));
        Assert.Equal((43, t.AddMinutes(10)), (reads.Single().BuildId, reads.Single().FinishTime));
        Assert.All(await harness.RunsAsync(), r => Assert.Equal(CollectorRun.Succeeded, r.Outcome));
    }

    [Fact]
    public async Task Another_error_fails_the_run_and_the_next_run_reads_it_again()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Tasks");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, (7, 41, t.AddHours(-2), "succeeded"));
        var failing = true;
        var server = new Server(_ => failing
            ? FakeAdo.Json("{\"message\":\"down\"}", HttpStatusCode.InternalServerError)
            : FakeAdo.Json(Timeline(Task(1, _nuGet, "NuGetCommand"))));
        harness.Clients.Serve("Tasks", server.Handler);

        await harness.TickAsync();
        Assert.Equal(CollectorRun.Failed, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Empty((await StoredAsync(harness)).Reads);

        failing = false;
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, (await harness.RunsAsync())[^1].Outcome);
        Assert.Equal("NuGetCommand", Assert.Single((await StoredAsync(harness)).Usages).TaskName);
    }

    [Fact]
    public async Task Reads_at_most_MaxTimelinesPerRun_never_read_pipelines_first_and_the_rest_next_run()
    {
        await using var harness = await StartAsync(new() { ["Collector:Jobs:TaskUsage:MaxTimelinesPerRun"] = "10" });
        var profile = await harness.AddProfileAsync("Tasks");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, [.. Enumerable.Range(1, 15).Select(d => (d, d * 100, t.AddHours(-1), "succeeded"))]);
        var server = new Server(_ => FakeAdo.Json(Timeline(Task(1, _nuGet, "NuGetCommand"))));
        harness.Clients.Serve("Tasks", server.Handler);

        await harness.TickAsync();
        Assert.Equal(10, server.Read.Count);

        // Every pipeline read so far has a newer run and is due again, but the five never read come first.
        await SeedAsync(harness, profile.Id, [.. server.Read.Select(build => (build / 100, build + 1, t.AddMinutes(1), "succeeded"))]);
        harness.Clock.Advance(TimeSpan.FromHours(6));
        await harness.TickAsync();

        var second = server.Read.Skip(10).ToList();
        Assert.Equal(10, second.Count);
        Assert.Equal(5, second.Count(build => build % 100 == 0));
        Assert.Equal(15, (await StoredAsync(harness)).Reads.Count);
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_on_its_own_and_succeeds()
    {
        await using var harness = await StartAsync(new() { ["Collector:RunTimeoutSeconds"] = "6" });
        var profile = await harness.AddProfileAsync("Slow");
        var t = harness.Clock.GetUtcNow();
        await SeedAsync(harness, profile.Id, [.. Enumerable.Range(1, 30).Select(d => (d, d * 100, t.AddHours(-1), "succeeded"))]);
        var server = new Server(_ => FakeAdo.Json(Timeline(Task(1, _nuGet, "NuGetCommand"))));
        var handler = server.Handler();
        // Each timeline takes 600 ms of the job's time (played by the clock): the job stops starting reads at 4.5 seconds.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            harness.Clock.Elapse(TimeSpan.FromMilliseconds(600));
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange(server.Read.Count, 1, 8);
        Assert.Equal(server.Read.Count, (await StoredAsync(harness)).Reads.Count);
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
            ["Collector:Jobs:TaskUsage:IntervalSeconds"] = "1800",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "taskUsage");
        var defaults = new CollectorOptions().Jobs.TaskUsage;

        Assert.Equal((true, 900, 200, 6), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxTimelinesPerRun, defaults.MinHoursBetweenReads));
        Assert.Equal(1800, job.Settings.IntervalSeconds);
    }

    [Theory]
    [InlineData("IntervalSeconds", 3601)]
    [InlineData("MaxTimelinesPerRun", 9)]
    [InlineData("MinHoursBetweenReads", 0)]
    public void Refuses_settings_out_of_range(string setting, int value)
    {
        var options = new CollectorOptions();
        _ = setting switch
        {
            "IntervalSeconds" => options.Jobs.TaskUsage.IntervalSeconds = value,
            "MaxTimelinesPerRun" => options.Jobs.TaskUsage.MaxTimelinesPerRun = value,
            _ => options.Jobs.TaskUsage.MinHoursBetweenReads = value,
        };

        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains($"Collector:Jobs:TaskUsage:{setting}", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_pipelines_after_the_builds_job_stored_their_runs()
    {
        await using var mock = await StartMockAsync();
        await using var harness = await CollectorHarness.StartAsync(configure: services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, BuildsJob>();
            services.AddSingleton<ICollectorJob, TaskUsageJob>();
        });
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = mock.Url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        var (usages, reads) = await StoredAsync(harness);

        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        Assert.NotEmpty(reads);
        Assert.NotEmpty(usages);
        var known = AdoPulse.MockAdo.Simulation.TaskCatalog.All.Select(task => (task.Id, task.Name, task.Version)).ToHashSet();
        Assert.All(usages, usage => Assert.Contains((usage.TaskId, usage.TaskName, usage.TaskVersion), known));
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-task-usage-tests",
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
