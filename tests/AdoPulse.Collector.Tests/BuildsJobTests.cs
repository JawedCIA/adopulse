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

/// <summary>F-032 criterion 1: the builds job.</summary>
public sealed class BuildsJobTests
{
    private const string Pat = "example-pat-for-builds-tests";
    private static readonly string[] _results = ["succeeded", "partiallySucceeded", "failed", "canceled"];

    private static string Time(DateTimeOffset? at) => at is null ? "null" : $"\"{at.Value:O}\"";

    private static string BuildJson(int id, string status, DateTimeOffset? start, DateTimeOffset? finish = null, string? result = null, int definitionId = 7) =>
        $"{{\"id\":{id},\"buildNumber\":\"20261118.{id}\",\"status\":\"{status}\",\"result\":{(result is null ? "null" : $"\"{result}\"")}," +
        $"\"queueTime\":{Time(start?.AddMinutes(-1))},\"startTime\":{Time(start)},\"finishTime\":{Time(finish)}," +
        $"\"definition\":{{\"id\":{definitionId},\"name\":\"Pipeline {definitionId}\"}},\"project\":{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}}}";

    private static string Record(string id, string? parent, string type, string name, int order, string state, string? result = null) =>
        $"{{\"id\":\"{id}\",\"parentId\":{(parent is null ? "null" : $"\"{parent}\"")},\"type\":\"{type}\",\"name\":\"{name}\",\"order\":{order}," +
        $"\"state\":\"{state}\",\"result\":{(result is null ? "null" : $"\"{result}\"")}}}";

    private const string StageA = "00000000-0000-0000-0000-00000000000a";
    private const string StageB = "00000000-0000-0000-0000-00000000000b";
    private const string Job = "00000000-0000-0000-0000-00000000000c";

    /// <summary>
    /// One project "Platform": the given running and completed builds (completed ones filtered by
    /// minTime as the server does); a timeline for each running build. Records each request's full URL.
    /// </summary>
    private sealed class Server(
        Func<IReadOnlyList<string>> running,
        Func<DateTimeOffset?, IReadOnlyList<(DateTimeOffset Finish, string Json)>> completed,
        Func<int, HttpResponseMessage>? timeline = null)
    {
        public List<Uri> Requests { get; } = [];

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            lock (Requests)
            {
                Requests.Add(uri);
            }
            var path = uri.AbsolutePath;
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}]}}"));
            }
            if (path.EndsWith("/timeline", StringComparison.Ordinal))
            {
                var id = int.Parse(path.Split('/')[^2], CultureInfo.InvariantCulture);
                return Task.FromResult(timeline?.Invoke(id) ?? FakeAdo.Json(
                    $"{{\"id\":\"{Guid.NewGuid()}\",\"records\":[" +
                    string.Join(',',
                        Record(Job, StageB, "Job", "Deploy job", 1, "inProgress"),
                        Record(StageB, null, "Stage", "Deploy", 2, "inProgress"),
                        Record(StageA, null, "Stage", "Build", 1, "completed", "succeeded")) + "]}"));
            }
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (query["statusFilter"] == "inProgress")
            {
                var items = running();
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{items.Count},\"value\":[{string.Join(',', items)}]}}"));
            }
            var since = query["minTime"] is { } text ? DateTimeOffset.Parse(text, CultureInfo.InvariantCulture) : (DateTimeOffset?)null;
            var done = completed(since).Where(item => since is null || item.Finish >= since).Select(item => item.Json).ToList();
            return Task.FromResult(FakeAdo.Json($"{{\"count\":{done.Count},\"value\":[{string.Join(',', done)}]}}"));
        });
    }

    private static Task<CollectorHarness> StartAsync() =>
        CollectorHarness.StartAsync(configure: services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, BuildsJob>();
        });

    private static async Task<(List<CompletedBuild> Completed, List<RunningBuild> Running, List<BuildsCapture> Captures)> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
        return (
            await db.CompletedBuilds.AsNoTracking().OrderBy(b => b.BuildId).ToListAsync(TestContext.Current.CancellationToken),
            await db.RunningBuilds.AsNoTracking().OrderBy(b => b.Id).ToListAsync(TestContext.Current.CancellationToken),
            await db.BuildsCaptures.AsNoTracking().OrderBy(c => c.Id).ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Running_builds_are_stored_with_their_stages_in_timeline_order()
    {
        await using var harness = await StartAsync();
        var profile = await harness.AddProfileAsync("Busy");
        var now = harness.Clock.GetUtcNow();
        var server = new Server(() => [BuildJson(41, "inProgress", now.AddMinutes(-3))], _ => []);
        harness.Clients.Serve("Busy", server.Handler);

        await harness.TickAsync();
        var (_, running, captures) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var build = Assert.Single(running);
        Assert.Equal((profile.Id, "DefaultCollection", "Platform", 41, 7, "Pipeline 7", "20261118.41", now.AddMinutes(-3), now),
            (build.ProfileId, build.Collection, build.ProjectName, build.BuildId, build.DefinitionId, build.DefinitionName, build.BuildNumber, build.StartTime, build.CapturedAt));
        // Only Stage records, in their timeline order, whatever order the server listed them in.
        Assert.Equal(
            [("Build", 1, "completed", (string?)"succeeded"), ("Deploy", 2, "inProgress", null)],
            build.Stages.Select(stage => (stage.Name, stage.Order, stage.State, stage.Result)));
        var capture = Assert.Single(captures);
        Assert.Equal((profile.Id, "DefaultCollection", now, 1), (capture.ProfileId, capture.Collection, capture.CapturedAt, capture.Running));
    }

    [Fact]
    public async Task A_run_with_nothing_running_still_records_its_capture()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Quiet");
        harness.Clients.Serve("Quiet", new Server(() => [], _ => []).Handler);

        await harness.TickAsync();
        var (_, running, captures) = await StoredAsync(harness);

        Assert.Empty(running);
        Assert.Equal(0, Assert.Single(captures).Running);
    }

    [Fact]
    public async Task A_build_whose_timeline_is_gone_is_kept_without_stages()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Racy");
        var now = harness.Clock.GetUtcNow();
        var server = new Server(() => [BuildJson(41, "inProgress", now)], _ => [], _ => FakeAdo.Json("{\"message\":\"gone\"}", HttpStatusCode.NotFound));
        harness.Clients.Serve("Racy", server.Handler);

        await harness.TickAsync();
        var (_, running, _) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Empty(Assert.Single(running).Stages);
    }

    [Fact]
    public async Task The_first_run_reads_completed_builds_of_the_last_7_days_and_later_runs_only_newer_ones()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("History");
        var now = harness.Clock.GetUtcNow();
        var finished = new List<(DateTimeOffset, string)>
        {
            (now.AddDays(-8), BuildJson(1, "completed", now.AddDays(-8).AddMinutes(-10), now.AddDays(-8), "succeeded")),
            (now.AddDays(-2), BuildJson(2, "completed", now.AddDays(-2).AddMinutes(-10), now.AddDays(-2), "failed")),
            (now.AddMinutes(-5), BuildJson(3, "completed", now.AddMinutes(-15), now.AddMinutes(-5), "succeeded")),
        };
        var server = new Server(() => [], _ => finished);
        harness.Clients.Serve("History", server.Handler);

        await harness.TickAsync();
        Assert.Equal([2, 3], (await StoredAsync(harness)).Completed.Select(build => build.BuildId));
        Assert.Equal(now.AddDays(-7), MinTimes(server).Single());

        finished.Add((now.AddSeconds(30), BuildJson(4, "completed", now.AddMinutes(-9), now.AddSeconds(30), "canceled")));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        server.Requests.Clear();
        await harness.TickAsync();

        var completed = (await StoredAsync(harness)).Completed;
        // Builds 2 and 3 come back in the overlap and are not stored twice.
        Assert.Equal([2, 3, 4], completed.Select(build => build.BuildId));
        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
        // The next window starts a little before the newest stored finish time, never 7 days back again.
        Assert.Equal(now.AddMinutes(-5) - BuildsJob.Overlap, MinTimes(server).Single());
        var four = completed.Single(build => build.BuildId == 4);
        Assert.Equal(("Platform", "Pipeline 7", now.AddMinutes(-9), now.AddSeconds(30), "canceled"),
            (four.ProjectName, four.DefinitionName, four.StartTime, four.FinishTime, four.Result));
    }

    [Fact]
    public async Task A_backfill_bigger_than_one_run_is_spread_over_runs_and_kept_as_it_goes()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Busy");
        var now = harness.Clock.GetUtcNow();
        var total = BuildsJob.MaxCompletedPerRun + 150;
        // One finished build a minute, oldest first, all within the last 7 days.
        var finished = Enumerable.Range(1, total)
            .Select(i => (Finish: now.AddMinutes(-total - 1 + i), Json: ""))
            .Select(item => (item.Finish, BuildJson(
                (int)(item.Finish - now).TotalMinutes + total + 1, "completed", item.Finish.AddMinutes(-5), item.Finish, "succeeded")))
            .ToList();
        harness.Clients.Serve("Busy", new Server(() => [], _ => finished).Handler);

        await harness.TickAsync();
        Assert.Equal(BuildsJob.MaxCompletedPerRun, (await StoredAsync(harness)).Completed.Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        await harness.TickAsync();

        var stored = (await StoredAsync(harness)).Completed;
        Assert.Equal(total, stored.Count);
        Assert.Equal(total, stored.Select(build => build.BuildId).Distinct().Count());
        Assert.All(await harness.RunsAsync(), run => Assert.Equal(CollectorRun.Succeeded, run.Outcome));
    }

    [Fact]
    public async Task Running_builds_are_kept_even_when_reading_finished_builds_fails()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Flaky");
        var now = harness.Clock.GetUtcNow();
        var server = new Server(() => [BuildJson(41, "inProgress", now.AddMinutes(-3))], _ => []);
        var handler = server.Handler();
        harness.Clients.Serve("Flaky", () => new FakeAdo((request, token) =>
            request.RequestUri!.Query.Contains("statusFilter=completed", StringComparison.Ordinal)
                ? Task.FromResult(FakeAdo.Json("{\"message\":\"boom\"}", HttpStatusCode.BadRequest))
                : Forward(handler, request, token)));

        await harness.TickAsync();
        var (_, running, captures) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Failed, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(41, Assert.Single(running).BuildId);
        Assert.Equal(1, Assert.Single(captures).Running);
    }

    private static Task<HttpResponseMessage> Forward(FakeAdo handler, HttpRequestMessage request, CancellationToken token) =>
        new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);

    private static List<DateTimeOffset> MinTimes(Server server) =>
        [.. server.Requests
            .Select(uri => System.Web.HttpUtility.ParseQueryString(uri.Query))
            .Where(query => query["statusFilter"] == "completed")
            .Select(query => DateTimeOffset.Parse(query["minTime"]!, CultureInfo.InvariantCulture))];

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_builds_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoBuilds", null, new ProbeArea { Area = "build", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Builds are not", run.Error, StringComparison.Ordinal);
        Assert.Empty((await StoredAsync(harness)).Captures);
    }

    [Fact]
    public async Task Is_registered_with_a_60_second_default_and_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:Builds:IntervalSeconds"] = "120",
        });

        var builds = harness.Services.GetServices<ICollectorJob>().Single(job => job.Name == "builds");

        Assert.Equal((true, 60), (new CollectorOptions().Jobs.Builds.Enabled, new CollectorOptions().Jobs.Builds.IntervalSeconds));
        Assert.Equal(120, builds.Settings.IntervalSeconds);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(3601)]
    public void Refuses_an_interval_out_of_range(int seconds)
    {
        var options = new CollectorOptions();
        options.Jobs.Builds.IntervalSeconds = seconds;

        var result = new CollectorOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains("Collector:Jobs:Builds:IntervalSeconds", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_completed_builds_from_the_mock()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-builds-tests",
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
        var (completed, _, captures) = await StoredAsync(harness);

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.NotEmpty(completed);
        Assert.All(completed, build =>
        {
            Assert.Contains(build.Result, _results);
            Assert.True(build.FinishTime >= harness.Clock.GetUtcNow().AddDays(-7));
            Assert.False(string.IsNullOrEmpty(build.DefinitionName));
        });
        Assert.Single(captures);
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
