using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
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

/// <summary>F-050 criterion 1: the usage job.</summary>
public sealed partial class UsageJobTests
{
    private const string Pat = "example-pat-for-usage-tests";

    private sealed record Person(string Id, string Name, string Account);

    private static readonly Person _ann = new("11111111-0000-0000-0000-000000000001", "Ann Lee", @"FABRIKAM\ann");
    private static readonly Person _bob = new("11111111-0000-0000-0000-000000000002", "Bob Ray", @"FABRIKAM\bob");
    private static readonly Person _cat = new("11111111-0000-0000-0000-000000000003", "Cat Kim", @"FABRIKAM\cat");

    private sealed record Change(int Id, Person By, DateTimeOffset At);

    private sealed record BuildRun(int Id, Person For, DateTimeOffset Queued, DateTimeOffset Finished);

    private sealed record PullRequest(int Id, Person By, DateTimeOffset Created);

    private sealed record Push(int Id, string Repository, Person By, DateTimeOffset At);

    /// <summary>One project, "Platform", with two repositories; every kind of activity, and failures on request.</summary>
    private sealed partial class Server
    {
        public List<Change> Changes { get; } = [];
        public List<BuildRun> Builds { get; } = [];
        public List<PullRequest> PullRequests { get; } = [];
        public List<Push> Pushes { get; } = [];
        public HashSet<string> Failing { get; } = [];
        public List<string> Queries { get; } = [];

        [GeneratedRegex(@"\[System\.ChangedDate\] >= '([^']+)'")]
        private static partial Regex ChangedSince();

        private static string Identity(Person person) =>
            $"{{\"id\":\"{person.Id}\",\"displayName\":\"{person.Name}\",\"uniqueName\":{JsonSerializer.Serialize(person.Account)}}}";

        private static HttpResponseMessage List(IEnumerable<string> items)
        {
            var values = items.ToList();
            return FakeAdo.Json($"{{\"count\":{values.Count},\"value\":[{string.Join(',', values)}]}}");
        }

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            lock (Queries)
            {
                Queries.Add(path + uri.Query);
            }
            string Kind() => path.Contains("/wit/", StringComparison.Ordinal) ? "workItem" : path.Contains("/build/", StringComparison.Ordinal) ? "build"
                : path.Contains("/pullrequests", StringComparison.Ordinal) ? "pullRequest" : path.Contains("/pushes", StringComparison.Ordinal) ? "push" : "";
            if (Failing.Contains(Kind()))
            {
                return Task.FromResult(FakeAdo.Json("{\"message\":\"down\"}", HttpStatusCode.InternalServerError));
            }
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(List([$"{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}"]));
            }
            if (path.EndsWith("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                var text = JsonDocument.Parse(request.Content!.ReadAsStringAsync(CancellationToken.None).Result).RootElement.GetProperty("query").GetString()!;
                lock (Queries)
                {
                    Queries.Add(text);
                }
                var since = DateTimeOffset.Parse(ChangedSince().Match(text).Groups[1].Value, CultureInfo.InvariantCulture);
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                var ids = Changes.Where(change => change.At >= since).OrderBy(change => change.At).ThenBy(change => change.Id).Take(top);
                return Task.FromResult(FakeAdo.Json($"{{\"workItems\":[{string.Join(',', ids.Select(change => $"{{\"id\":{change.Id}}}"))}]}}"));
            }
            if (path.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                Assert.Equal("System.ChangedBy,System.ChangedDate", query["fields"]);
                var ids = query["ids"]!.Split(',').Select(id => int.Parse(id, CultureInfo.InvariantCulture)).ToHashSet();
                return Task.FromResult(List(Changes.Where(change => ids.Contains(change.Id)).Select(change =>
                    $"{{\"id\":{change.Id},\"fields\":{{\"System.ChangedBy\":{Identity(change.By)},\"System.ChangedDate\":\"{change.At:O}\"}}}}")));
            }
            if (path.EndsWith("/_apis/build/builds", StringComparison.Ordinal))
            {
                Assert.Equal(("completed", "finishTimeAscending"), (query["statusFilter"], query["queryOrder"]));
                var since = DateTimeOffset.Parse(query["minTime"]!, CultureInfo.InvariantCulture);
                return Task.FromResult(List(Builds.Where(build => build.Finished >= since).OrderBy(build => build.Finished).Select(build =>
                    $"{{\"id\":{build.Id},\"status\":\"completed\",\"queueTime\":\"{build.Queued:O}\",\"finishTime\":\"{build.Finished:O}\",\"requestedFor\":{Identity(build.For)}}}")));
            }
            if (path.EndsWith("/_apis/git/repositories", StringComparison.Ordinal))
            {
                return Task.FromResult(List(["{\"id\":\"aaaaaaaa-0000-0000-0000-000000000001\",\"name\":\"Platform\"}", "{\"id\":\"aaaaaaaa-0000-0000-0000-000000000002\",\"name\":\"Platform-api\"}"]));
            }
            if (path.EndsWith("/_apis/git/pullrequests", StringComparison.Ordinal))
            {
                Assert.Equal("active", query["searchCriteria.status"]);
                var skip = int.Parse(query["$skip"]!, CultureInfo.InvariantCulture);
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                return Task.FromResult(List(PullRequests.Skip(skip).Take(top).Select(pr =>
                    $"{{\"pullRequestId\":{pr.Id},\"status\":\"active\",\"creationDate\":\"{pr.Created:O}\",\"createdBy\":{Identity(pr.By)}}}")));
            }
            if (path.EndsWith("/pushes", StringComparison.Ordinal))
            {
                var repository = path.Split('/')[^2];
                var since = DateTimeOffset.Parse(query["searchCriteria.fromDate"]!, CultureInfo.InvariantCulture);
                var skip = int.Parse(query["$skip"]!, CultureInfo.InvariantCulture);
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                return Task.FromResult(List(Pushes.Where(push => push.Repository == repository && push.At >= since).OrderByDescending(push => push.At)
                    .Skip(skip).Take(top).Select(push => $"{{\"pushId\":{push.Id},\"date\":\"{push.At:O}\",\"pushedBy\":{Identity(push.By)}}}")));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });
    }

    private const string Repo1 = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string Repo2 = "aaaaaaaa-0000-0000-0000-000000000002";

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, UsageJob>();
        });

    private static async Task<List<UserActivity>> ActivityAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().UserActivities.AsNoTracking()
            .OrderBy(row => row.Kind).ThenBy(row => row.Account).ThenBy(row => row.Hour).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static DateTimeOffset HourOf(DateTimeOffset at) => new(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_first_run_looks_back_30_days_and_counts_each_kind_per_person_project_and_hour()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Usage");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Changes.AddRange([new(1, _ann, now.AddHours(-3)), new(2, _ann, now.AddHours(-3).AddMinutes(5)), new(3, _bob, now.AddDays(-2)), new(4, _cat, now.AddDays(-40))]);
        server.Builds.AddRange([new(10, _ann, now.AddHours(-5), now.AddHours(-4)), new(11, _cat, now.AddDays(-41), now.AddDays(-40))]);
        server.PullRequests.AddRange([new(20, _bob, now.AddDays(-1)), new(21, _bob, now.AddDays(-45))]);
        server.Pushes.AddRange([new(30, Repo1, _ann, now.AddHours(-1)), new(31, Repo1, _ann, now.AddHours(-1).AddMinutes(1)), new(32, Repo2, _cat, now.AddDays(-3))]);
        harness.Clients.Serve("Usage", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Contains(server.Queries, text => text.Contains($"[System.ChangedDate] >= '{now.AddDays(-30).UtcDateTime:yyyy-MM-dd'T'HH:mm:ss.fff'Z'}'", StringComparison.Ordinal));
        var rows = await ActivityAsync(harness);
        Assert.Equal(
            [
                ("build", @"FABRIKAM\ann", HourOf(now.AddHours(-5)), 1),
                ("pullRequest", @"FABRIKAM\bob", HourOf(now.AddDays(-1)), 1),
                ("push", @"FABRIKAM\ann", HourOf(now.AddHours(-1)), 2),
                ("push", @"FABRIKAM\cat", HourOf(now.AddDays(-3)), 1),
                ("workItem", @"FABRIKAM\ann", HourOf(now.AddHours(-3)), 2),
                ("workItem", @"FABRIKAM\bob", HourOf(now.AddDays(-2)), 1),
            ],
            rows.Select(row => (row.Kind, row.Account, row.Hour, row.Count)));
        Assert.All(rows, row => Assert.Equal(("DefaultCollection", "Platform"), (row.Collection, row.Project)));
        Assert.Equal(("Ann Lee", _ann.Id), (rows[0].DisplayName, rows[0].PersonId));
    }

    [Fact]
    public async Task Later_runs_count_only_what_is_new_and_add_to_the_hour_it_happened_in()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Again");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Changes.Add(new(1, _ann, now.AddMinutes(-20)));
        server.PullRequests.Add(new(20, _bob, now.AddMinutes(-20)));
        server.Pushes.Add(new(30, Repo1, _ann, now.AddMinutes(-20)));
        harness.Clients.Serve("Again", server.Handler);
        await harness.TickAsync();

        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        var later = harness.Clock.GetUtcNow();
        server.Changes[0] = server.Changes[0] with { At = later.AddMinutes(-1) };
        server.Pushes.Add(new(31, Repo1, _ann, later.AddMinutes(-1)));
        server.PullRequests.Add(new(22, _cat, later.AddMinutes(-2)));
        await harness.TickAsync();

        var rows = await ActivityAsync(harness);
        Assert.Equal(1, rows.Single(row => row.Kind == "pullRequest" && row.Account == @"FABRIKAM\bob").Count);
        Assert.Equal(1, rows.Single(row => row.Kind == "pullRequest" && row.Account == @"FABRIKAM\cat").Count);
        Assert.Equal(2, rows.Where(row => row.Kind == "push").Sum(row => row.Count));
        Assert.Equal(2, rows.Where(row => row.Kind == "workItem").Sum(row => row.Count));
    }

    [Fact]
    public async Task A_failed_read_skips_that_kind_keeps_its_position_and_the_run_succeeds()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Partial");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Changes.Add(new(1, _ann, now.AddHours(-1)));
        server.Pushes.Add(new(30, Repo1, _ann, now.AddHours(-1)));
        // Work items are read first: the kinds after them are still read and saved.
        server.Failing.Add("workItem");
        harness.Clients.Serve("Partial", server.Handler);

        await harness.TickAsync();
        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.Equal(["push"], (await ActivityAsync(harness)).Select(row => row.Kind));

        server.Failing.Clear();
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal(1, (await ActivityAsync(harness)).Single(row => row.Kind == "workItem").Count);
    }

    [Fact]
    public async Task A_read_bigger_than_the_cap_continues_from_where_it_stopped()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Usage:MaxItemsPerRun"] = "200" });
        await harness.AddProfileAsync("Many");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 450; id++)
        {
            server.Changes.Add(new(id, _ann, now.AddDays(-5).AddMinutes(id)));
            server.Builds.Add(new(1000 + id, _bob, now.AddDays(-5).AddMinutes(id), now.AddDays(-5).AddMinutes(id + 1)));
        }
        harness.Clients.Serve("Many", server.Handler);

        int Total(List<UserActivity> rows, string kind) => rows.Where(row => row.Kind == kind).Sum(row => row.Count);
        await harness.TickAsync();
        Assert.Equal((200, 200), (Total(await ActivityAsync(harness), "workItem"), Total(await ActivityAsync(harness), "build")));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal((400, 400), (Total(await ActivityAsync(harness), "workItem"), Total(await ActivityAsync(harness), "build")));
        harness.Clock.Advance(TimeSpan.FromMinutes(15));
        await harness.TickAsync();
        Assert.Equal((450, 450), (Total(await ActivityAsync(harness), "workItem"), Total(await ActivityAsync(harness), "build")));
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_and_succeeds()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Slow");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Changes.Add(new(1, _ann, now.AddHours(-1)));
        server.Pushes.Add(new(30, Repo1, _ann, now.AddHours(-1)));
        var handler = server.Handler();
        // Each work item read takes 5 seconds of the job's time (played by the clock): the job stops at 4.5.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/wit/workitems", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.DoesNotContain(server.Queries, text => text.Contains("/pushes", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Someone_without_an_id_is_not_counted()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoId");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.Pushes.Add(new(30, Repo1, new Person("", "Ghost", "ghost"), now.AddHours(-1)));
        harness.Clients.Serve("NoId", server.Handler);

        await harness.TickAsync();

        Assert.Empty(await ActivityAsync(harness));
    }

    [Fact]
    public async Task Is_registered_every_15_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:Usage:IntervalSeconds"] = "600" });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "usage");
        var defaults = new CollectorOptions().Jobs.Usage;

        Assert.Equal((true, 900, 5000), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxItemsPerRun));
        Assert.Equal(600, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.Usage.MaxItemsPerRun = 199;
        Assert.Contains("Collector:Jobs:Usage:MaxItemsPerRun must be at least 200", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_who_was_active_on_the_mock()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-usage-tests",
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
        await harness.AddProfileAsync("Mock");
        harness.Clients.Serve("Mock", _ => AdoClient.Create(new AdoConnection { BaseUrl = url, AuthMode = AdoAuthMode.Pat, Secret = Pat }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var rows = await ActivityAsync(harness);
        Assert.Equal(["build", "pullRequest", "push", "workItem"], rows.Select(row => row.Kind).Distinct().Order());
        Assert.All(rows, row =>
        {
            Assert.StartsWith("Mock User ", row.DisplayName, StringComparison.Ordinal);
            Assert.True(row.Hour >= harness.Clock.GetUtcNow().AddDays(-31) && row.Count > 0);
        });
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
