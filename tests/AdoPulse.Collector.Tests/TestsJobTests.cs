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

/// <summary>F-042 criteria 1 and 3: the tests job.</summary>
public sealed class TestsJobTests
{
    private const string Pat = "example-pat-for-tests-job";

    private static ProbeArea Analytics(string status) => new() { Area = "analytics", Status = status };

    /// <summary>
    /// One project "Platform": the given test runs, answered by Runs - Query for the window asked (by last update,
    /// paged by $top), and a flaky tests answer from Analytics. Records the windows and OData queries asked.
    /// </summary>
    private sealed class Server
    {
        public List<(int Id, DateTimeOffset Updated, string State, int BuildId, int Definition, int Total, int Passed, int Failed)> Runs { get; } = [];

        public List<(DateTimeOffset Min, DateTimeOffset Max)> Windows { get; } = [];

        public List<string> AskedProjects { get; } = [];

        public List<string> ODataQueries { get; } = [];

        public List<string> Projects { get; } = ["Platform"];

        public string FlakyRows { get; set; } =
            "{\"Pipeline\":{\"PipelineName\":\"Platform CI\"},\"Test\":{\"TestName\":\"Orders_Retry_Flaky007\",\"ContainerName\":\"PlatformCI.Tests.dll\"}," +
            "\"ResultCount\":10,\"ResultPassCount\":7,\"ResultFailCount\":3,\"ResultFlakyCount\":0}";

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                var projects = Projects.Select(name => $"{{\"id\":\"{Guid.NewGuid()}\",\"name\":\"{name}\"}}");
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{Projects.Count},\"value\":[{string.Join(',', projects)}]}}"));
            }
            if (path.EndsWith("/_apis/test/runs", StringComparison.Ordinal))
            {
                var min = DateTimeOffset.Parse(query["minLastUpdatedDate"]!, CultureInfo.InvariantCulture);
                var max = DateTimeOffset.Parse(query["maxLastUpdatedDate"]!, CultureInfo.InvariantCulture);
                Assert.True(max - min <= TimeSpan.FromDays(7), $"window {min:O} to {max:O}");
                Assert.Equal("true", query["isAutomated"]);
                lock (Windows)
                {
                    Windows.Add((min, max));
                    AskedProjects.Add(path.Split('/')[^4]);
                }
                var runs = Runs.Where(run => run.Updated >= min && run.Updated <= max).Select(run =>
                    $"{{\"id\":{run.Id},\"state\":\"{run.State}\",\"isAutomated\":true,\"build\":{{\"id\":\"{run.BuildId}\"}},\"pipelineReference\":{{\"pipelineId\":{run.Definition}}}," +
                    $"\"totalTests\":{run.Total},\"passedTests\":{run.Passed},\"unanalyzedTests\":{run.Failed},\"incompleteTests\":0,\"notApplicableTests\":0," +
                    $"\"startedDate\":\"{run.Updated.AddMinutes(-2):O}\",\"completedDate\":\"{run.Updated:O}\",\"lastUpdatedDate\":\"{run.Updated:O}\"}}").ToList();
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{runs.Count},\"value\":[{string.Join(',', runs)}]}}"));
            }
            if (path.Contains("/_odata/v4.0-preview/TestResultsDaily", StringComparison.Ordinal))
            {
                lock (ODataQueries)
                {
                    ODataQueries.Add(query["$apply"]!);
                }
                return Task.FromResult(FakeAdo.Json($"{{\"value\":[{FlakyRows}]}}"));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });
    }

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, TestsJob>();
        });

    private static async Task<T> ReadAsync<T>(CollectorHarness harness, Func<AdoPulseDbContext, Task<T>> read)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>());
    }

    private static Task<List<TestRunRecord>> RunsAsync(CollectorHarness harness) =>
        ReadAsync(harness, db => db.TestRunRecords.AsNoTracking().OrderBy(run => run.RunId).ToListAsync(TestContext.Current.CancellationToken));

    private static Task<List<FlakyTest>> FlakyAsync(CollectorHarness harness) =>
        ReadAsync(harness, db => db.FlakyTests.AsNoTracking().OrderBy(flaky => flaky.WindowDays).ToListAsync(TestContext.Current.CancellationToken));

    private static async Task StoreBuildAsync(CollectorHarness harness, Guid profile, int buildId, int definition, string name)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        db.CompletedBuilds.Add(new CompletedBuild
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            ProjectName = "Platform",
            BuildId = buildId,
            DefinitionId = definition,
            DefinitionName = name,
            BuildNumber = $"20261119.{buildId}",
            FinishTime = harness.Clock.GetUtcNow().AddHours(-1),
            Result = "succeeded",
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task The_first_run_reads_30_days_in_7_day_windows_and_stores_each_completed_run_with_its_pipeline()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Tests");
        var now = harness.Clock.GetUtcNow();
        await StoreBuildAsync(harness, profile.Id, 501, 7, "Platform CI");
        var server = new Server();
        server.Runs.Add((1, now.AddDays(-20), "Completed", 501, 7, 40, 38, 2));
        server.Runs.Add((2, now.AddDays(-1), "Completed", 502, 8, 30, 30, 0));
        server.Runs.Add((3, now.AddMinutes(-5), "InProgress", 503, 7, 40, 10, 0));
        server.Runs.Add((4, now.AddDays(-40), "Completed", 504, 7, 40, 40, 0));
        harness.Clients.Serve("Tests", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(now.AddDays(-30), server.Windows.Min(window => window.Min));
        Assert.Equal(now, server.Windows.Max(window => window.Max));
        Assert.Equal(5, server.Windows.Count);
        var runs = await RunsAsync(harness);
        Assert.Equal([1, 2], runs.Select(run => run.RunId));
        Assert.Equal(("Platform", 7, "Platform CI", 501, 40, 38, 2, 120d),
            (runs[0].Project, runs[0].DefinitionId, runs[0].PipelineName, runs[0].BuildId, runs[0].Total, runs[0].Passed, runs[0].Failed, runs[0].DurationSeconds));
        // A build not stored (yet) still names its pipeline by id.
        Assert.Equal((8, "Pipeline 8"), (runs[1].DefinitionId, runs[1].PipelineName));
        var scan = await ReadAsync(harness, db => db.TestsScans.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken));
        Assert.Equal(((DateTimeOffset?)now, now.AddMinutes(-10)), (scan.ReadThroughAt, scan.UpdatedSince));
    }

    [Fact]
    public async Task Later_runs_read_from_where_the_last_one_ended_and_store_each_run_once()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Again");
        var server = new Server();
        server.Runs.Add((1, harness.Clock.GetUtcNow().AddDays(-2), "Completed", 501, 7, 40, 38, 2));
        harness.Clients.Serve("Again", server.Handler);
        await harness.TickAsync();
        server.Windows.Clear();

        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        server.Runs.Add((2, harness.Clock.GetUtcNow().AddMinutes(-1), "Completed", 502, 7, 40, 40, 0));
        await harness.TickAsync();

        var window = Assert.Single(server.Windows);
        Assert.Equal(harness.Clock.GetUtcNow().AddMinutes(-15), window.Min);
        Assert.Equal([1, 2], (await RunsAsync(harness)).Select(run => run.RunId));
    }

    [Fact]
    public async Task With_analytics_flaky_tests_are_refreshed_for_both_windows_at_most_hourly()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Flaky", null, Analytics("available"));
        var server = new Server();
        harness.Clients.Serve("Flaky", server.Handler);

        await harness.TickAsync();

        Assert.Equal(2, server.ODataQueries.Count);
        var day = harness.Clock.GetUtcNow().AddDays(-7).UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        Assert.Contains(server.ODataQueries, apply => apply.StartsWith($"filter(Workflow eq 'Build' and DateSK ge {day})", StringComparison.Ordinal));
        var flaky = await FlakyAsync(harness);
        Assert.Equal([7, 30], flaky.Select(row => row.WindowDays));
        Assert.All(flaky, row => Assert.Equal(("Platform", "Platform CI", "Orders_Retry_Flaky007", "PlatformCI.Tests.dll", 7, 3),
            (row.Project, row.PipelineName, row.TestName, row.ContainerName, row.Passed, row.Failed)));

        harness.Clock.Advance(TimeSpan.FromMinutes(30));
        await harness.TickAsync();
        Assert.Equal(2, server.ODataQueries.Count);

        server.FlakyRows = "";
        harness.Clock.Advance(TimeSpan.FromMinutes(31));
        await harness.TickAsync();
        Assert.Equal(4, server.ODataQueries.Count);
        // The snapshot is replaced: no flaky tests any more.
        Assert.Empty(await FlakyAsync(harness));
    }

    [Theory]
    [InlineData("notAvailable")]
    [InlineData(null)]
    public async Task Without_analytics_no_flaky_tests_are_asked_for(string? status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Plain", null, status is null ? [] : [Analytics(status)]);
        var server = new Server();
        harness.Clients.Serve("Plain", server.Handler);

        await harness.TickAsync();

        Assert.Empty(server.ODataQueries);
        Assert.Empty(await FlakyAsync(harness));
        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_test_runs_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoTests", null, new ProbeArea { Area = "test", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Test runs are not", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_and_the_next_run_continues_from_where_it_stopped()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Slow");
        var server = new Server();
        var handler = server.Handler();
        // Each window takes 1.5 seconds of the job's time (played by the clock): the job starts windows at 0, 1.5, and 3
        // and stops at 4.5, inside the 6-second limit.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/test/runs", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(1.5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange(server.Windows.Count, 1, 3);
        var reached = server.Windows.Max(window => window.Max);
        server.Windows.Clear();
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();
        // A full window was read to its end, so the next run starts there; only the window that reaches now
        // starts the next one a little earlier.
        Assert.Equal(reached, server.Windows.Min(window => window.Min));
    }

    [Fact]
    public async Task A_run_out_of_time_leaves_the_next_projects_for_the_next_run()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Two");
        var server = new Server();
        server.Projects.Add("Payments");
        var handler = server.Handler();
        // The first project's first window takes the whole budget (played by the clock).
        harness.Clients.Serve("Two", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.Contains("/Platform/_apis/test/runs", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(["Platform"], server.AskedProjects.Distinct());
    }

    [Fact]
    public async Task Is_registered_every_5_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Tests:IntervalSeconds"] = "600",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "tests");

        Assert.Equal((true, 300), (new CollectorOptions().Jobs.Tests.Enabled, new CollectorOptions().Jobs.Tests.IntervalSeconds));
        Assert.Equal(600, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.Tests.IntervalSeconds = 5;
        Assert.Contains("Collector:Jobs:Tests:IntervalSeconds", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_test_runs_and_flaky_tests()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-tests-job",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        await using var mock = builder.Build();
        MockHost.ConfigurePipeline(mock);
        await mock.StartAsync(TestContext.Current.CancellationToken);
        var url = new Uri(mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");

        await using var harness = await StartAsync();
        harness.Clock.Advance(DateTimeOffset.UtcNow - harness.Clock.GetUtcNow());
        await harness.AddProfileAsync("Mock", null, Analytics("available"));
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var runs = await RunsAsync(harness);
        Assert.NotEmpty(runs);
        Assert.All(runs, run => Assert.Equal(run.Total, run.Passed + run.Failed + run.NotApplicable + run.Incomplete));
        Assert.Contains(runs, run => run.Failed > 0);
        var flaky = await FlakyAsync(harness);
        Assert.Contains(flaky, row => row.WindowDays == 7 && row.TestName.Contains("Flaky", StringComparison.Ordinal));
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
