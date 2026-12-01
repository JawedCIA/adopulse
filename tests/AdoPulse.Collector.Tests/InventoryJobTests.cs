using System.Net;
using AdoPulse.Collector.Jobs;
using AdoPulse.Collector.Tests.Support;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Collector.Tests;

/// <summary>
/// F-076 criteria 1 and 2: the inventory job reads each project's counts and the facts behind "active" (a run, a work
/// item change, or at least N commits in 6 months), the cheap checks first, commits only when needed and only up to N,
/// at most one full pass a day, resuming after its time budget.
/// </summary>
public sealed class InventoryJobTests
{
    private static readonly ProbeArea[] _all =
    [
        new() { Area = "core", Status = "available" }, new() { Area = "build", Status = "available" },
        new() { Area = "git", Status = "available" }, new() { Area = "workItems", Status = "available" },
    ];

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, InventoryJob>();
        });

    private static async Task<List<InventoryProject>> ProjectsAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().InventoryProjects.AsNoTracking()
            .OrderBy(row => row.Name).ToListAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A server with five projects: "Builds" ran a pipeline, "Changes" changed a work item, "Commits" only committed
    /// (3 commits in each of its 2 repositories), "Dormant" did nothing, and "Ignores Dates" returns old commits as if
    /// the server ignored the date filter. Records every request (method and path with query).
    /// </summary>
    private sealed class Server
    {
        public List<string> Requests { get; } = [];
        public List<string> Projects { get; } = ["Builds", "Changes", "Commits", "Dormant", "Ignores Dates"];
        public HttpStatusCode ReleaseStatus { get; set; } = HttpStatusCode.OK;
        public Action<string>? OnProject { get; set; }

        public FakeAdo Fake(CollectorHarness harness) => new((request, _) =>
        {
            var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
            var query = Uri.UnescapeDataString(request.RequestUri.Query);
            lock (Requests)
            {
                Requests.Add($"{request.Method} {path}{query}");
            }
            var recent = harness.Clock.GetUtcNow().AddDays(-3).ToString("O");
            var old = harness.Clock.GetUtcNow().AddDays(-400).ToString("O");
            string Body(params string[] items) => $"{{\"count\":{items.Length},\"value\":[{string.Join(',', items)}]}}";
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(Body([.. Projects.Select((name, index) =>
                    $"{{\"id\":\"00000000-0000-0000-0000-00000000000{index + 1}\",\"name\":\"{name}\",\"state\":\"wellFormed\"}}")])));
            }
            // /tfs/{collection}/{project}/_apis/...
            var project = path.Split('/')[3];
            if (path.EndsWith("/_apis/build/definitions", StringComparison.Ordinal))
            {
                OnProject?.Invoke(project);
                return Task.FromResult(FakeAdo.Json(Body("{\"id\":1,\"name\":\"CI\"}", "{\"id\":2,\"name\":\"Nightly\"}", "{\"id\":3,\"name\":\"Docs\"}")));
            }
            if (path.EndsWith("/_apis/release/definitions", StringComparison.Ordinal))
            {
                return Task.FromResult(ReleaseStatus == HttpStatusCode.OK
                    ? FakeAdo.Json(Body("{\"id\":1,\"name\":\"Release\"}"))
                    : FakeAdo.Json("{\"message\":\"no\"}", ReleaseStatus));
            }
            if (path.EndsWith("/_apis/git/repositories", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(Body(
                    "{\"id\":\"aaaaaaaa-0000-0000-0000-000000000001\",\"name\":\"app\"}",
                    "{\"id\":\"aaaaaaaa-0000-0000-0000-000000000002\",\"name\":\"lib\"}")));
            }
            if (path.EndsWith("/_apis/build/builds", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(project == "Builds"
                    ? Body($"{{\"id\":9,\"buildNumber\":\"1\",\"status\":\"completed\",\"result\":\"succeeded\",\"finishTime\":\"{recent}\"}}")
                    : Body()));
            }
            if (path.EndsWith("/_apis/wit/wiql", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(project == "Changes"
                    ? "{\"queryType\":\"flat\",\"workItems\":[{\"id\":7}]}"
                    : "{\"queryType\":\"flat\",\"workItems\":[]}"));
            }
            if (path.Contains("/commits", StringComparison.Ordinal))
            {
                var top = int.Parse(System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query)["searchCriteria.$top"]!, System.Globalization.CultureInfo.InvariantCulture);
                var date = project == "Ignores Dates" ? old : project == "Commits" ? recent : null;
                var commits = date is null ? [] : Enumerable.Range(1, Math.Min(top, 3))
                    .Select(n => $"{{\"commitId\":\"c{n}\",\"committer\":{{\"name\":\"Ann\",\"date\":\"{date}\"}}}}").ToArray();
                return Task.FromResult(FakeAdo.Json(Body(commits)));
            }
            if (path.EndsWith("/_apis/wit/workitemtypes", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json(Body(
                    "{\"name\":\"Bug\",\"referenceName\":\"Microsoft.VSTS.WorkItemTypes.Bug\"}",
                    "{\"name\":\"Testfall\",\"referenceName\":\"Microsoft.VSTS.WorkItemTypes.TestCase\"}")));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"unexpected\"}", HttpStatusCode.NotFound));
        });
    }

    [Fact]
    public async Task A_pass_stores_each_projects_counts_and_the_facts_behind_active()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Server", null, _all);
        var server = new Server();
        harness.Clients.Serve("Server", () => server.Fake(harness));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var rows = (await ProjectsAsync(harness)).ToDictionary(row => row.Name);
        Assert.Equal(5, rows.Count);
        Assert.All(rows.Values, row => Assert.Equal((3, 1, 2, "Testfall", 5), (row.BuildPipelines, row.ReleasePipelines, row.Repositories, row.TestCaseType, row.CommitsCap)));
        Assert.Equal((true, false, 0), (rows["Builds"].HadRun, rows["Builds"].HadWorkItemChange, rows["Builds"].RecentCommits));
        Assert.Equal((false, true, 0), (rows["Changes"].HadRun, rows["Changes"].HadWorkItemChange, rows["Changes"].RecentCommits));
        Assert.Equal((false, false, 5), (rows["Commits"].HadRun, rows["Commits"].HadWorkItemChange, rows["Commits"].RecentCommits));
        Assert.Equal((false, false, 0), (rows["Dormant"].HadRun, rows["Dormant"].HadWorkItemChange, rows["Dormant"].RecentCommits));
        // Old commits count for nothing, even when the server ignores the date filter.
        Assert.Equal(0, rows["Ignores Dates"].RecentCommits);
    }

    [Fact]
    public async Task Commits_are_read_only_when_needed_and_never_beyond_n()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Server", null, _all);
        var server = new Server();
        harness.Clients.Serve("Server", () => server.Fake(harness));

        await harness.TickAsync();

        // A run or a work item change already decides: no commit is read for those projects.
        Assert.DoesNotContain(server.Requests, request => request.Contains("/Builds/", StringComparison.Ordinal) && request.Contains("/commits", StringComparison.Ordinal));
        Assert.DoesNotContain(server.Requests, request => request.Contains("/Changes/", StringComparison.Ordinal) && request.Contains("/commits", StringComparison.Ordinal));
        // At most N across repositories: 3 from the first, then only the 2 still needed from the second.
        var commitTops = server.Requests.Where(request => request.Contains("/Commits/", StringComparison.Ordinal) && request.Contains("/commits", StringComparison.Ordinal))
            .Select(request => request[(request.IndexOf("searchCriteria.$top=", StringComparison.Ordinal) + 20)..].Split('&')[0]).ToList();
        Assert.Equal(["5", "2"], commitTops);
        // The cheap checks ask for one result at most.
        Assert.All(server.Requests.Where(request => request.Contains("/build/builds", StringComparison.Ordinal)), request => Assert.Contains("$top=1", request, StringComparison.Ordinal));
        Assert.All(server.Requests.Where(request => request.Contains("/wit/wiql", StringComparison.Ordinal)), request => Assert.Contains("$top=1", request, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Areas_the_account_may_not_read_are_left_unknown_and_never_asked()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Server", null,
            new ProbeArea { Area = "core", Status = "available" }, new ProbeArea { Area = "build", Status = "available" },
            new ProbeArea { Area = "git", Status = "notPermitted" }, new ProbeArea { Area = "workItems", Status = "notPermitted" });
        var server = new Server { ReleaseStatus = HttpStatusCode.Forbidden };
        harness.Clients.Serve("Server", () => server.Fake(harness));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.All(await ProjectsAsync(harness), row => Assert.Equal(((int?)3, (int?)null, (int?)null, (string?)null), (row.BuildPipelines, row.ReleasePipelines, row.Repositories, row.TestCaseType)));
        Assert.DoesNotContain(server.Requests, request => request.Contains("/git/", StringComparison.Ordinal) || request.Contains("/wit/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_full_pass_runs_at_most_once_a_day_and_then_drops_projects_gone_from_the_server()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Server", null, _all);
        var server = new Server();
        harness.Clients.Serve("Server", () => server.Fake(harness));
        await harness.TickAsync();
        var asked = server.Requests.Count;

        harness.Clock.Advance(TimeSpan.FromHours(2));
        await harness.TickAsync();
        Assert.Equal(asked, server.Requests.Count);

        server.Projects.Remove("Dormant");
        harness.Clock.Advance(TimeSpan.FromHours(23));
        await harness.TickAsync();

        Assert.DoesNotContain(await ProjectsAsync(harness), row => row.Name == "Dormant");
        Assert.Equal(4, (await ProjectsAsync(harness)).Count);
    }

    [Fact]
    public async Task A_pass_stopped_by_its_time_budget_resumes_where_it_stopped_and_drops_nothing_meanwhile()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "10" });
        await harness.AddProfileAsync("Server", null, _all);
        var server = new Server();
        // Reading the second project uses up the run's budget (75% of 10 seconds).
        server.OnProject = project =>
        {
            if (project == "Changes")
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(8));
            }
        };
        harness.Clients.Serve("Server", () => server.Fake(harness));

        await harness.TickAsync();
        Assert.Equal(["Builds", "Changes"], (await ProjectsAsync(harness)).Select(row => row.Name));

        server.OnProject = null;
        harness.Clock.Advance(TimeSpan.FromHours(1));
        await harness.TickAsync();

        Assert.Equal(["Builds", "Changes", "Commits", "Dormant", "Ignores Dates"], (await ProjectsAsync(harness)).Select(row => row.Name));
        Assert.Equal(1, server.Requests.Count(request => request.Contains("/Builds/_apis/build/definitions", StringComparison.Ordinal)));
    }
}
