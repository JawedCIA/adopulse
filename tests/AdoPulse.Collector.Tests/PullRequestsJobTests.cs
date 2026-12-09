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

/// <summary>F-043 criterion 1: the pull requests job.</summary>
public sealed class PullRequestsJobTests
{
    private const string Pat = "example-pat-for-pull-request-tests";

    private sealed record Pr(int Id, string Status, DateTimeOffset Created, DateTimeOffset? Closed = null, string Title = "Add retry",
        bool Draft = false, string Merge = "succeeded", int[]? Votes = null, bool RequiredFirst = false);

    /// <summary>One project "Platform": pull requests listed newest first by status with $top/$skip, and by id.</summary>
    private sealed class Server
    {
        public List<Pr> PullRequests { get; } = [];

        public List<string> Listed { get; } = [];

        public List<int> ById { get; } = [];

        private static string Json(Pr pr) =>
            $"{{\"pullRequestId\":{pr.Id},\"status\":\"{pr.Status}\",\"title\":\"{pr.Title}\",\"isDraft\":{(pr.Draft ? "true" : "false")}," +
            $"\"mergeStatus\":\"{pr.Merge}\",\"creationDate\":\"{pr.Created:O}\"{(pr.Closed is { } closed ? $",\"closedDate\":\"{closed:O}\"" : "")}," +
            "\"targetRefName\":\"refs/heads/main\",\"createdBy\":{\"displayName\":\"Jane Author\",\"uniqueName\":\"CORP\\\\jane\"}," +
            $"\"repository\":{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform-api\"}}," +
            $"\"reviewers\":[{string.Join(',', (pr.Votes ?? []).Select((vote, index) => $"{{\"displayName\":\"Rev {index}\",\"vote\":{vote},\"isRequired\":{(index == 0 && pr.RequiredFirst ? "true" : "false")}}}"))}]}}";

        public FakeAdo Handler() => new((request, _) =>
        {
            var uri = request.RequestUri!;
            var path = Uri.UnescapeDataString(uri.AbsolutePath);
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            if (path.EndsWith("/_apis/projects", StringComparison.Ordinal))
            {
                return Task.FromResult(FakeAdo.Json($"{{\"count\":1,\"value\":[{{\"id\":\"{Guid.Empty}\",\"name\":\"Platform\"}}]}}"));
            }
            if (path.EndsWith("/_apis/git/pullrequests", StringComparison.Ordinal))
            {
                var status = query["searchCriteria.status"]!;
                var top = int.Parse(query["$top"]!, CultureInfo.InvariantCulture);
                var skip = int.Parse(query["$skip"]!, CultureInfo.InvariantCulture);
                lock (Listed)
                {
                    Listed.Add($"{status}:{skip}");
                }
                var page = PullRequests.Where(pr => pr.Status == status).OrderByDescending(pr => pr.Id).Skip(skip).Take(top).Select(Json).ToList();
                return Task.FromResult(FakeAdo.Json($"{{\"count\":{page.Count},\"value\":[{string.Join(',', page)}]}}"));
            }
            if (path.Contains("/_apis/git/pullrequests/", StringComparison.Ordinal))
            {
                var id = int.Parse(path.Split('/')[^1], CultureInfo.InvariantCulture);
                lock (ById)
                {
                    ById.Add(id);
                }
                var found = PullRequests.FirstOrDefault(pr => pr.Id == id);
                return Task.FromResult(found is null ? FakeAdo.Json("{\"message\":\"gone\"}", HttpStatusCode.NotFound) : FakeAdo.Json(Json(found)));
            }
            return Task.FromResult(FakeAdo.Json("{\"message\":\"no route\"}", HttpStatusCode.NotFound));
        });
    }

    private static Task<CollectorHarness> StartAsync(Dictionary<string, string?>? settings = null) =>
        CollectorHarness.StartAsync(settings ?? [], services =>
        {
            CollectorHarness.OnlyJobs()(services);
            services.AddSingleton<ICollectorJob, PullRequestsJob>();
        });

    private static async Task<List<PullRequestRecord>> StoredAsync(CollectorHarness harness)
    {
        await using var scope = harness.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().PullRequestRecords.AsNoTracking()
            .OrderBy(pr => pr.PullRequestId).ToListAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Open_pull_requests_are_stored_with_review_counts_and_no_names_and_closed_ones_of_the_last_30_days()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Prs");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.PullRequests.Add(new Pr(10, "active", now.AddDays(-3), Title: new string('t', 300), Votes: [10, 5, -10, -5, 0], RequiredFirst: false));
        server.PullRequests.Add(new Pr(11, "active", now.AddHours(-2), Draft: true, Merge: "conflicts", Votes: [0], RequiredFirst: true));
        server.PullRequests.Add(new Pr(9, "completed", now.AddDays(-12), now.AddDays(-10)));
        server.PullRequests.Add(new Pr(8, "abandoned", now.AddDays(-6), now.AddDays(-5)));
        server.PullRequests.Add(new Pr(2, "completed", now.AddDays(-50), now.AddDays(-45)));
        harness.Clients.Serve("Prs", server.Handler);

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        var stored = await StoredAsync(harness);
        Assert.Equal([8, 9, 10, 11], stored.Select(pr => pr.PullRequestId));
        var ten = stored.Single(pr => pr.PullRequestId == 10);
        Assert.Equal(("Platform", "Platform-api", "refs/heads/main", "active", 200, 2, 1, 1, 0),
            (ten.Project, ten.Repository, ten.TargetBranch, ten.Status, ten.Title.Length, ten.Approvals, ten.Rejections, ten.WaitingForAuthor, ten.RequiredWithoutVote));
        var eleven = stored.Single(pr => pr.PullRequestId == 11);
        Assert.Equal((true, "conflicts", 1), (eleven.IsDraft, eleven.MergeStatus, eleven.RequiredWithoutVote));
        Assert.Equal(("abandoned", now.AddDays(-5)), (stored[0].Status, stored[0].ClosedDate!.Value));
        // Nothing about who wrote or reviewed a pull request is kept: no stored text holds the author's or reviewers' names.
        var texts = stored.SelectMany(pr => typeof(PullRequestRecord).GetProperties()
            .Where(property => property.PropertyType == typeof(string)).Select(property => (string)property.GetValue(pr)!)).ToList();
        Assert.DoesNotContain(texts, text => text.Contains("Jane", StringComparison.Ordinal) || text.Contains("CORP", StringComparison.Ordinal) || text.Contains("Rev ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_pull_request_that_left_the_open_set_is_read_by_id_and_one_that_is_gone_is_dropped()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Moves");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        server.PullRequests.Add(new Pr(3, "active", now.AddDays(-90)));
        server.PullRequests.Add(new Pr(4, "active", now.AddDays(-1)));
        harness.Clients.Serve("Moves", server.Handler);
        await harness.TickAsync();

        // An old pull request completes (it sits deep in the completed list) and another is deleted.
        server.PullRequests[0] = new Pr(3, "completed", now.AddDays(-90), now.AddMinutes(2));
        server.PullRequests.RemoveAt(1);
        for (var id = 100; id < 400; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-2), now.AddDays(-1)));
        }
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();

        var stored = await StoredAsync(harness);
        Assert.Contains(3, server.ById);
        Assert.Contains(4, server.ById);
        var three = stored.Single(pr => pr.PullRequestId == 3);
        Assert.Equal(("completed", now.AddMinutes(2)), (three.Status, three.ClosedDate!.Value));
        Assert.DoesNotContain(stored, pr => pr.PullRequestId == 4);
    }

    [Fact]
    public async Task Later_runs_stop_reading_closed_pages_at_one_holding_only_known_pull_requests()
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("Known");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 250; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-5), now.AddDays(-4)));
        }
        harness.Clients.Serve("Known", server.Handler);
        await harness.TickAsync();
        Assert.Equal(250, (await StoredAsync(harness)).Count);

        server.Listed.Clear();
        server.PullRequests.Add(new Pr(251, "completed", now.AddHours(-1), now));
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();

        // The first page holds the new one; the second holds only known ones, so reading stops there.
        Assert.Equal(["completed:0", "completed:100"], server.Listed.Where(entry => entry.StartsWith("completed", StringComparison.Ordinal)));
        Assert.Equal(251, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task Closed_pull_requests_read_in_one_run_are_capped_and_the_rest_come_next_time()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:PullRequests:MaxClosedPerRun"] = "200" });
        await harness.AddProfileAsync("Busy");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 450; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-3), now.AddDays(-2)));
        }
        harness.Clients.Serve("Busy", server.Handler);

        await harness.TickAsync();
        Assert.Equal(200, (await StoredAsync(harness)).Count);
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();

        Assert.Equal(450, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task A_deep_backlog_resumes_where_it_stopped_rather_than_from_the_top()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:PullRequests:MaxClosedPerRun"] = "200" });
        await harness.AddProfileAsync("Deep");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 650; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-3), now.AddDays(-2)));
        }
        harness.Clients.Serve("Deep", server.Handler);
        await harness.TickAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();
        Assert.Equal(400, (await StoredAsync(harness)).Count);

        server.Listed.Clear();
        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();

        // The top page, then straight to one page before where the last run stopped (400), never the pages between;
        // two new pages reach the cap of 200.
        Assert.Equal(["completed:0", "completed:300", "completed:400", "completed:500"],
            server.Listed.Where(entry => entry.StartsWith("completed", StringComparison.Ordinal)));
        Assert.Equal(600, (await StoredAsync(harness)).Count);

        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        await harness.TickAsync();
        Assert.Equal(650, (await StoredAsync(harness)).Count);
    }

    [Fact]
    public async Task Abandoned_pull_requests_are_read_even_while_a_long_completed_backlog_uses_the_cap()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:Jobs:PullRequests:MaxClosedPerRun"] = "200" });
        await harness.AddProfileAsync("Mixed");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 450; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-3), now.AddDays(-2)));
        }
        for (var id = 1001; id <= 1050; id++)
        {
            server.PullRequests.Add(new Pr(id, "abandoned", now.AddDays(-3), now.AddDays(-2)));
        }
        harness.Clients.Serve("Mixed", server.Handler);

        await harness.TickAsync();

        var stored = await StoredAsync(harness);
        Assert.Equal(50, stored.Count(pr => pr.Status == "abandoned"));
        // The cap is checked before each page, so the page that crosses it is still stored whole.
        Assert.InRange(stored.Count(pr => pr.Status == "completed"), 150, 150 + PullRequestsJob.PageSize);
    }

    [Theory]
    [InlineData("notPermitted")]
    [InlineData("notAvailable")]
    public async Task A_profile_without_git_is_skipped(string status)
    {
        await using var harness = await StartAsync();
        await harness.AddProfileAsync("NoGit", null, new ProbeArea { Area = "git", Status = status });

        await harness.TickAsync();

        var run = Assert.Single(await harness.RunsAsync());
        Assert.Equal(CollectorRun.Skipped, run.Outcome);
        Assert.Contains("Pull requests are not", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_stops_reading_in_time_and_succeeds()
    {
        await using var harness = await StartAsync(new Dictionary<string, string?> { ["Collector:RunTimeoutSeconds"] = "6" });
        await harness.AddProfileAsync("Slow");
        var now = harness.Clock.GetUtcNow();
        var server = new Server();
        for (var id = 1; id <= 900; id++)
        {
            server.PullRequests.Add(new Pr(id, "completed", now.AddDays(-3), now.AddDays(-2)));
        }
        var handler = server.Handler();
        // Each page takes 1.5 seconds of the job's time (played by the clock): the job starts pages at 0, 1.5, and 3 and stops at 4.5, inside the 6-second limit.
        harness.Clients.Serve("Slow", () => new FakeAdo(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/_apis/git/pullrequests", StringComparison.Ordinal))
            {
                harness.Clock.Elapse(TimeSpan.FromSeconds(1.5));
            }
            return await new HttpMessageInvoker(handler, disposeHandler: false).SendAsync(request, token);
        }));

        await harness.TickAsync();

        Assert.Equal(CollectorRun.Succeeded, Assert.Single(await harness.RunsAsync()).Outcome);
        Assert.InRange(server.Listed.Count, 1, 3);
    }

    [Fact]
    public async Task Is_registered_every_5_minutes_by_default_with_its_own_settings()
    {
        await using var harness = await CollectorHarness.StartAsync(new Dictionary<string, string?>
        {
            ["Collector:Jobs:PullRequests:IntervalSeconds"] = "600",
        });

        var job = harness.Services.GetServices<ICollectorJob>().Single(candidate => candidate.Name == "pullRequests");
        var defaults = new CollectorOptions().Jobs.PullRequests;

        Assert.Equal((true, 300, 1000), (defaults.Enabled, defaults.IntervalSeconds, defaults.MaxClosedPerRun));
        Assert.Equal(600, job.Settings.IntervalSeconds);
        var options = new CollectorOptions();
        options.Jobs.PullRequests.MaxClosedPerRun = 99;
        Assert.Contains("Collector:Jobs:PullRequests:MaxClosedPerRun", new CollectorOptionsValidator().Validate(null, options).FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_the_mocks_open_and_closed_pull_requests()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-pull-request-tests",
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
        var stored = await StoredAsync(harness);
        Assert.Contains(stored, pr => pr.Status == "active");
        Assert.Contains(stored, pr => pr.Status == "completed" && pr.ClosedDate >= harness.Clock.GetUtcNow().AddDays(-30));
        Assert.Contains(stored, pr => pr.Approvals > 0);
        Assert.All(stored.Where(pr => pr.Status != "active"), pr => Assert.True(pr.ClosedDate >= harness.Clock.GetUtcNow().AddDays(-30)));
        await mock.StopAsync(TestContext.Current.CancellationToken);
    }
}
