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

/// <summary>F-033 criterion 1: the builds job reads each failed build's failing stage, job, task, and error.</summary>
public sealed class BuildFailureDetailsTests
{
    private const string Pat = "example-pat-for-failure-tests";

    /// <summary>The mock fails a build, with an error, at one of its four middle tasks.</summary>
    private static readonly string[] _mockMiddleTasks = ["Restore", "Build", "Test", "Publish artifacts"];

    private static string Time(DateTimeOffset? at) => at is null ? "null" : $"\"{at.Value:O}\"";

    private static string BuildJson(int id, DateTimeOffset finish, string result) =>
        $"{{\"id\":{id},\"buildNumber\":\"20261118.{id}\",\"status\":\"completed\",\"result\":\"{result}\"," +
        $"\"queueTime\":{Time(finish.AddMinutes(-12))},\"startTime\":{Time(finish.AddMinutes(-10))},\"finishTime\":{Time(finish)}," +
        $"\"definition\":{{\"id\":7,\"name\":\"Pipeline 7\"}},\"project\":{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}}}";

    private static string Record(
        string id, string? parent, string type, string name, int order, string? result,
        DateTimeOffset? start = null, params (string Type, string Message)[] issues) =>
        $"{{\"id\":\"{id}\",\"parentId\":{(parent is null ? "null" : $"\"{parent}\"")},\"type\":\"{type}\",\"name\":\"{name}\",\"order\":{order}," +
        $"\"state\":\"completed\",\"result\":{(result is null ? "null" : $"\"{result}\"")},\"startTime\":{Time(start)}," +
        $"\"errorCount\":{issues.Count(issue => issue.Type == "error")},\"warningCount\":{issues.Count(issue => issue.Type == "warning")}," +
        $"\"issues\":[{string.Join(',', issues.Select(issue => $"{{\"type\":\"{issue.Type}\",\"message\":\"{issue.Message}\"}}"))}]}}";

    private static string Id(int n) => $"00000000-0000-0000-0000-{n:000000000000}";

    /// <summary>
    /// Two stages; the second ("Verify") holds a phase, a job ("Linux"), and tasks, where "Test" fails first and
    /// "Lint" fails later (though its order is lower). Records are listed out of order, so only the parent links say what belongs where.
    /// </summary>
    private static string FailedTimeline(DateTimeOffset at, string message = "Test failed.") =>
        $"{{\"id\":\"{Guid.NewGuid()}\",\"records\":[" + string.Join(',',
            // Lint is listed first by order but started later: the first failure is the one that happened first.
            Record(Id(13), Id(12), "Task", "Lint", 0, "failed", at.AddMinutes(4), ("error", "Lint failed.")),
            Record(Id(11), Id(10), "Phase", "Linux", 1, "failed", at),
            Record(Id(14), Id(12), "Task", "Publish", 4, "skipped"),
            Record(Id(12), Id(11), "Job", "Linux", 1, "failed", at, ("error", "The job failed.")),
            Record(Id(15), Id(12), "Task", "Test", 2, "failed", at.AddMinutes(2), ("warning", "Slow test."), ("error", message), ("error", "Second error.")),
            Record(Id(16), Id(12), "Task", "Checkout", 1, "succeeded", at.AddMinutes(1)),
            Record(Id(1), null, "Stage", "Build", 1, "succeeded", at.AddMinutes(-5)),
            Record(Id(10), null, "Stage", "Verify", 2, "failed", at)) + "]}";

    /// <summary>One project "Platform" with the given completed builds and a timeline per build id.</summary>
    private sealed class Server(IReadOnlyList<string> builds, Func<int, HttpResponseMessage> timeline)
    {
        public List<int> Timelines { get; } = [];

        public FakeAdo Handler() => new((request, _) =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}]}}"));
            }
            if (path.EndsWith("/timeline", StringComparison.Ordinal))
            {
                var id = int.Parse(path.Split('/')[^2], CultureInfo.InvariantCulture);
                lock (Timelines)
                {
                    Timelines.Add(id);
                }
                return Task.FromResult(timeline(id));
            }
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
            var items = query["statusFilter"] == "completed" ? builds : [];
            return Task.FromResult(FakeAdo.Json($"{{\"count\":{items.Count},\"value\":[{string.Join(',', items)}]}}"));
        });
    }

    private static Task<CollectorHarness> StartAsync(int maxDetails = 200) =>
        CollectorHarness.StartAsync(
            new Dictionary<string, string?> { ["Collector:Jobs:Builds:MaxFailureDetailsPerRun"] = maxDetails.ToString(CultureInfo.InvariantCulture) },
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<ICollectorJob, BuildsJob>();
            });

    private static async Task<List<CompletedBuild>> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().CompletedBuilds.AsNoTracking()
            .OrderBy(b => b.BuildId).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_failed_build_records_its_first_failed_task_with_its_job_stage_and_first_error()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Failing");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server([BuildJson(40, finish, "failed")], _ => FakeAdo.Json(FailedTimeline(finish.AddMinutes(-10))));
        harness.Clients.Serve("Failing", server.Handler);

        await harness.TickAsync();

        var build = Assert.Single(await StoredAsync(harness));
        Assert.Equal(("read", "Verify", "Linux", "Test", "Test failed."),
            (build.FailureDetails, build.FailedStage, build.FailedJob, build.FailedTask, build.FailureMessage));
        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
    }

    [Fact]
    public async Task The_error_message_is_kept_to_500_characters()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Verbose");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server([BuildJson(40, finish, "failed")], _ => FakeAdo.Json(FailedTimeline(finish.AddMinutes(-10), new string('x', 900))));
        harness.Clients.Serve("Verbose", server.Handler);

        await harness.TickAsync();

        Assert.Equal(new string('x', 500), Assert.Single(await StoredAsync(harness)).FailureMessage);
    }

    [Fact]
    public async Task Without_an_error_on_the_task_the_jobs_error_is_kept_and_an_abandoned_task_counts_as_failed()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Abandoned");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var timeline = $"{{\"id\":\"{Guid.NewGuid()}\",\"records\":[" + string.Join(',',
            Record(Id(1), null, "Stage", "Build", 1, "failed"),
            Record(Id(2), Id(1), "Phase", "Build", 1, "failed"),
            Record(Id(3), Id(2), "Job", "Build", 1, "failed", null, ("error", "The agent stopped responding.")),
            Record(Id(4), Id(3), "Task", "Restore", 1, "abandoned", finish.AddMinutes(-5))) + "]}";
        harness.Clients.Serve("Abandoned", new Server([BuildJson(40, finish, "failed")], _ => FakeAdo.Json(timeline)).Handler);

        await harness.TickAsync();

        var build = Assert.Single(await StoredAsync(harness));
        Assert.Equal(("Build", "Build", "Restore", "The agent stopped responding."),
            (build.FailedStage, build.FailedJob, build.FailedTask, build.FailureMessage));
    }

    [Fact]
    public async Task Only_failed_builds_are_read_and_each_only_once()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Mixed");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server(
            [BuildJson(40, finish, "succeeded"), BuildJson(41, finish, "canceled"), BuildJson(42, finish, "partiallySucceeded"), BuildJson(43, finish, "failed")],
            _ => FakeAdo.Json(FailedTimeline(finish.AddMinutes(-10))));
        harness.Clients.Serve("Mixed", server.Handler);

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        Assert.Equal([43], server.Timelines);
        var stored = await StoredAsync(harness);
        Assert.All(stored.Where(build => build.Result != "failed"), build => Assert.Null(build.FailureDetails));
    }

    [Fact]
    public async Task Timeline_reads_are_capped_per_run_newest_first_and_the_rest_catch_up_later()
    {
        await using var harness = await StartAsync(maxDetails: 2);
        await harness.AddProfileAsync("Burst");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server(
            [.. Enumerable.Range(40, 5).Select(id => BuildJson(id, finish.AddMinutes(id), "failed"))],
            _ => FakeAdo.Json(FailedTimeline(finish)));
        harness.Clients.Serve("Burst", server.Handler);

        await harness.TickAsync();
        Assert.Equal([44, 43], server.Timelines);

        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        Assert.Equal([44, 43, 42, 41, 40], server.Timelines);
        Assert.All(await StoredAsync(harness), build => Assert.Equal("read", build.FailureDetails));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task A_build_whose_timeline_cannot_be_read_is_kept_as_details_unavailable(HttpStatusCode status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Gone");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server([BuildJson(40, finish, "failed")], _ => FakeAdo.Json("{\"message\":\"No.\"}", status));
        harness.Clients.Serve("Gone", server.Handler);

        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        var build = Assert.Single(await StoredAsync(harness));
        Assert.Equal(("unavailable", (string?)null), (build.FailureDetails, build.FailedTask));
        // Not asked again.
        Assert.Single(server.Timelines);
        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
    }

    [Fact]
    public async Task A_failed_build_without_a_failed_task_is_read_with_what_the_timeline_has()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Empty");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server([BuildJson(40, finish, "failed")], _ => FakeAdo.Json($"{{\"id\":\"{Guid.NewGuid()}\",\"records\":[]}}"));
        harness.Clients.Serve("Empty", server.Handler);

        await harness.TickAsync();

        var build = Assert.Single(await StoredAsync(harness));
        Assert.Equal(("read", (string?)null, (string?)null, (string?)null), (build.FailureDetails, build.FailedStage, build.FailedTask, build.FailureMessage));
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_on_its_own_succeeds_and_the_next_run_continues()
    {
        await using var harness = await CollectorHarness.StartAsync(
            new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" },
            services =>
            {
                CollectorHarness.OnlyJobs()(services);
                services.AddSingleton<ICollectorJob, BuildsJob>();
            });
        await harness.AddProfileAsync("Slow");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var builds = Enumerable.Range(1, 30).Select(id => BuildJson(id, finish.AddMinutes(id), "failed")).ToList();
        var server = new Server(builds, _ => FakeAdo.Json(FailedTimeline(finish)));
        var handler = server.Handler();
        // Each timeline takes 600 ms of the job's time (played by the clock, not waited for): 30 would need 18
        // seconds, and the job stops starting reads at 4.5 seconds of its 6-second limit.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/timeline", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromMilliseconds(600));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var read = (await StoredAsync(harness)).Count(build => build.FailureDetails is not null);
        // Reads start at 0, 0.6, ... 4.2 seconds: at most eight before the budget is spent (fewer if the machine
        // itself is slow), never all thirty.
        Assert.InRange(read, 1, 8);
        // The builds themselves were all stored; only the details wait for the next run.
        Assert.Equal(30, (await StoredAsync(harness)).Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        Assert.True((await StoredAsync(harness)).Count(build => build.FailureDetails is not null) > read);
    }

    [Fact]
    public async Task Details_of_failures_already_stored_are_read_before_the_history_continues()
    {
        await using var harness = await StartAsync(maxDetails: 1);
        await harness.AddProfileAsync("Order");
        var finish = harness.Clock.GetUtcNow().AddHours(-1);
        var server = new Server([BuildJson(40, finish, "failed"), BuildJson(41, finish.AddMinutes(1), "failed")], _ => FakeAdo.Json(FailedTimeline(finish)));
        var historyFails = false;
        var handler = server.Handler();
        harness.Clients.Serve("Order", () => new FakeAdo(async (request, token) =>
            historyFails && request.RequestUri!.Query.Contains("statusFilter=completed", StringComparison.Ordinal)
                ? FakeAdo.Json("{\"message\":\"Down.\"}", HttpStatusCode.ServiceUnavailable)
                : await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token)));

        // Run 1 stores both failures and has time to read one (the newest), after the history.
        await harness.TickAsync();
        Assert.Equal([41], server.Timelines);

        // Run 2 reads the other one first, so it is read even though the history then fails.
        historyFails = true;
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        Assert.Equal([41, 40], server.Timelines);
        Assert.All(await StoredAsync(harness), build => Assert.Equal("read", build.FailureDetails));
    }

    [Fact]
    public void The_cap_defaults_to_200_and_must_be_at_least_1()
    {
        var options = new CollectorOptions();
        Assert.Equal(200, options.Jobs.Builds.MaxFailureDetailsPerRun);

        options.Jobs.Builds.MaxFailureDetailsPerRun = 0;
        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Collector:Jobs:Builds:MaxFailureDetailsPerRun", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_failing_task_of_the_mocks_failed_builds()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-failure-tests",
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
        // The mock's history is placed before its own start time, which is the real clock.
        harness.Clock.Advance(DateTimeOffset.UtcNow - harness.Clock.GetUtcNow());
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        var failed = (await StoredAsync(harness)).Where(build => build.Result == "failed").ToList();
        Assert.NotEmpty(failed);
        var read = failed.Where(build => build.FailureDetails == CompletedBuild.DetailsRead).ToList();
        Assert.NotEmpty(read);
        Assert.All(read, build =>
        {
            Assert.False(string.IsNullOrEmpty(build.FailedStage));
            Assert.False(string.IsNullOrEmpty(build.FailedJob));
            // An abandoned run stops at whichever task was running when the agent went away.
            Assert.Contains(build.FailedTask, MockAdo.Simulation.BuildTimeline.TaskNames);
        });
        var withError = read.Where(build => build.FailureMessage is not null).ToList();
        Assert.NotEmpty(withError);
        Assert.All(withError, build => Assert.Contains(build.FailedTask, _mockMiddleTasks));
    }
}
