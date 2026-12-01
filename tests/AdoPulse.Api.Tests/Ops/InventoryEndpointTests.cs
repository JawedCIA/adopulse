using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Ops;

/// <summary>
/// F-076 criterion 3: GET /api/ops/overview/inventory, the whole server's figures, each with its "as of" time and
/// status, and the same counts per collection. Figures from data already collected use the definitions of the pages
/// they link to; the inventory job's figures (projects, pipelines, repositories, test cases) are not collected until
/// it runs.
/// </summary>
[Trait("Category", "Integration")]
public sealed class InventoryEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _two = ["DefaultCollection", "Archive"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));
    private int _next;

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync()
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Prod ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = _two,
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

    private async Task<JsonElement> InventoryAsync(Guid profile)
    {
        using var client = Viewer();
        using var response = await client.GetAsync($"/api/ops/overview/inventory?connectionId={profile}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement.Clone();
    }

    private static CollectorRun Ran(Guid profile, string job, string collection, int minutesAgo = 1) => new()
    {
        ProfileId = profile,
        Collection = collection,
        Job = job,
        StartedAt = _now.AddMinutes(-minutesAgo - 1),
        FinishedAt = _now.AddMinutes(-minutesAgo),
        Outcome = "succeeded",
    };

    private static AgentSnapshot Agent(Guid profile, int pool, int agent, string collection, string status = "online") => new()
    {
        ProfileId = profile,
        Collection = collection,
        PoolId = pool,
        PoolName = $"Pool {pool}",
        AgentId = agent,
        AgentName = $"agent-{agent}",
        Status = status,
        Enabled = true,
        Busy = false,
        Version = "3.230.0",
        CapturedAt = _now.AddMinutes(-1),
    };

    private CompletedBuild Build(Guid profile, string collection, int daysAgo, string result = "succeeded") => new()
    {
        ProfileId = profile,
        Collection = collection,
        ProjectName = "Platform",
        BuildId = ++_next,
        DefinitionId = 1,
        DefinitionName = "Platform CI",
        BuildNumber = $"2026.{_next}",
        FinishTime = _now.AddDays(-daysAgo),
        Result = result,
    };

    private PullRequestRecord PullRequest(Guid profile, string collection, string status, int? closedDaysAgo) => new()
    {
        ProfileId = profile,
        Collection = collection,
        PullRequestId = ++_next,
        Project = "Platform",
        Repository = "app",
        TargetBranch = "refs/heads/main",
        Status = status,
        Title = "Change",
        MergeStatus = "succeeded",
        CreatedDate = _now.AddDays(-40),
        ClosedDate = closedDaysAgo is { } days ? _now.AddDays(-days) : null,
        SeenAt = _now,
    };

    private TestRunRecord TestRun(Guid profile, string collection, int daysAgo, int passed, int failed, int notApplicable = 0) => new()
    {
        ProfileId = profile,
        Collection = collection,
        RunId = ++_next,
        Project = "Platform",
        DefinitionId = 1,
        PipelineName = "Platform CI",
        BuildId = _next,
        State = "Completed",
        Total = passed + failed + notApplicable,
        Passed = passed,
        Failed = failed,
        NotApplicable = notApplicable,
        CompletedDate = _now.AddDays(-daysAgo),
    };

    private static UserActivity Activity(Guid profile, string collection, string person, int daysAgo) => new()
    {
        ProfileId = profile,
        Collection = collection,
        Project = "Platform",
        Hour = _now.AddDays(-daysAgo),
        Kind = "workItems",
        PersonId = person,
        DisplayName = person,
        Account = person,
        Count = 1,
    };

    private EnvironmentDeployment Deployment(Guid profile, string collection, int daysAgo, string result = "succeeded") => new()
    {
        ProfileId = profile,
        Collection = collection,
        Project = "Platform",
        Kind = "yaml",
        EnvironmentId = 1,
        Environment = "Production",
        RecordId = ++_next,
        Pipeline = "Platform CD",
        Result = result,
        FinishTime = _now.AddDays(-daysAgo),
    };

    private static WorkItemCount WorkItems(Guid profile, string collection, string type, int count) => new()
    {
        ProfileId = profile,
        Collection = collection,
        Project = "Platform",
        Type = type,
        State = "Active",
        Count = count,
        ComputedAt = _now.AddMinutes(-5),
    };

    private static void Figure(JsonElement figure, string status, long? value)
    {
        Assert.Equal(status, figure.GetProperty("status").GetString());
        if (value is null)
        {
            Assert.Equal(JsonValueKind.Null, figure.GetProperty("value").ValueKind);
        }
        else
        {
            Assert.Equal(value, figure.GetProperty("value").GetInt64());
        }
    }

    [Fact]
    public async Task Before_anything_is_collected_every_figure_says_so()
    {
        var profile = await ProfileAsync();

        var body = await InventoryAsync(profile);

        Assert.Equal(2, body.GetProperty("collections").GetInt32());
        Assert.Equal(0, body.GetProperty("collectionsAnswering").GetInt32());
        foreach (var figure in body.GetProperty("totals").EnumerateObject().Where(property => property.Value.ValueKind == JsonValueKind.Object))
        {
            Assert.Equal("notCollected", figure.Value.GetProperty("status").GetString());
        }
        Assert.Equal(5, body.GetProperty("activeCommitThreshold").GetInt32());
    }

    [Fact]
    public async Task Figures_use_the_definitions_of_the_pages_they_link_to()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Ran(profile, "agents", "DefaultCollection"), Ran(profile, "agents", "Archive"),
            Ran(profile, "builds", "DefaultCollection"), Ran(profile, "builds", "Archive"),
            Ran(profile, "pullRequests", "DefaultCollection"), Ran(profile, "pullRequests", "Archive"),
            Ran(profile, "tests", "DefaultCollection"), Ran(profile, "tests", "Archive"),
            Ran(profile, "usage", "DefaultCollection"), Ran(profile, "usage", "Archive"),
            Ran(profile, "environments", "DefaultCollection"), Ran(profile, "environments", "Archive"),
            Ran(profile, "workItems", "DefaultCollection"), Ran(profile, "workItems", "Archive"),
            Ran(profile, "platform", "DefaultCollection"),
            new PlatformCheck { ProfileId = profile, Collection = "DefaultCollection", CheckedAt = _now.AddMinutes(-1), Outcome = "success", DurationMilliseconds = 20 },
            // Server-wide pools seen through both collections count once: 2 pools, 3 agents, 2 online.
            Agent(profile, 1, 1, "DefaultCollection"), Agent(profile, 1, 2, "DefaultCollection", "offline"), Agent(profile, 2, 3, "DefaultCollection"),
            Agent(profile, 1, 1, "Archive"), Agent(profile, 1, 2, "Archive", "offline"), Agent(profile, 2, 3, "Archive"),
            // Runs: finished in 30 days, canceled left out; one older than the window.
            Build(profile, "DefaultCollection", 31), Build(profile, "DefaultCollection", 2), Build(profile, "DefaultCollection", 3, "failed"),
            Build(profile, "DefaultCollection", 4, "canceled"), Build(profile, "Archive", 5),
            // Pull requests merged (completed) and closed in 30 days.
            PullRequest(profile, "DefaultCollection", "completed", 2), PullRequest(profile, "DefaultCollection", "completed", 40),
            PullRequest(profile, "DefaultCollection", "abandoned", 2), PullRequest(profile, "Archive", "active", null),
            // Test runs: pass rate is passed / (total - not applicable), as on the Tests page.
            TestRun(profile, "DefaultCollection", 1, passed: 8, failed: 2, notApplicable: 5), TestRun(profile, "Archive", 45, passed: 1, failed: 0),
            // Active users: distinct people in 30 days.
            Activity(profile, "DefaultCollection", "ann", 1), Activity(profile, "DefaultCollection", "ann", 2), Activity(profile, "Archive", "bob", 3),
            Activity(profile, "Archive", "cat", 35),
            // Deployments: canceled and skipped left out.
            Deployment(profile, "DefaultCollection", 1), Deployment(profile, "DefaultCollection", 2, "canceled"),
            Deployment(profile, "Archive", 3, "skipped"), Deployment(profile, "Archive", 4, "failed"),
            WorkItems(profile, "DefaultCollection", "Bug", 10), WorkItems(profile, "Archive", "Task", 5));

        var body = await InventoryAsync(profile);
        var totals = body.GetProperty("totals");

        Assert.Equal(1, body.GetProperty("collectionsAnswering").GetInt32());
        Figure(totals.GetProperty("pools"), "ready", 2);
        Figure(totals.GetProperty("agents"), "ready", 3);
        Figure(totals.GetProperty("agentsOnline"), "ready", 2);
        Figure(totals.GetProperty("pipelineRuns30d"), "ready", 3);
        Figure(totals.GetProperty("pullRequestsMerged30d"), "ready", 1);
        Figure(totals.GetProperty("testRuns30d"), "ready", 1);
        Assert.Equal(0.8, totals.GetProperty("testPassRate30d").GetDouble(), 3);
        Figure(totals.GetProperty("activeUsers30d"), "ready", 2);
        Figure(totals.GetProperty("deployments30d"), "ready", 2);
        Figure(totals.GetProperty("workItems"), "ready", 15);
        Assert.Equal(_now.AddMinutes(-1), totals.GetProperty("pipelineRuns30d").GetProperty("asOf").GetDateTimeOffset());
        // The inventory job's figures wait for it.
        Figure(totals.GetProperty("teamProjects"), "notCollected", null);
        Figure(totals.GetProperty("activeTeamProjects"), "notCollected", null);
        Figure(totals.GetProperty("buildPipelines"), "notCollected", null);
        Figure(totals.GetProperty("releasePipelines"), "notCollected", null);
        Figure(totals.GetProperty("repositories"), "notCollected", null);
        Figure(totals.GetProperty("testCases"), "notCollected", null);
    }

    private static InventoryProject Project(Guid profile, string collection, string name, bool run = false, bool change = false, int commits = 0,
        int cap = 5, int? repositories = 2) => new()
        {
            ProfileId = profile,
            Collection = collection,
            ProjectId = Guid.NewGuid().ToString("D"),
            Name = name,
            BuildPipelines = 3,
            ReleasePipelines = 1,
            Repositories = repositories,
            HadRun = run,
            HadWorkItemChange = change,
            RecentCommits = commits,
            CommitsCap = cap,
            TestCaseType = "Testfall",
            ScannedAt = _now.AddHours(-1),
        };

    [Fact]
    public async Task The_inventory_jobs_figures_count_projects_active_ones_pipelines_repositories_and_test_cases()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            new InventoryScan { ProfileId = profile, Collection = "DefaultCollection", CompletedAt = _now.AddHours(-1) },
            new InventoryScan { ProfileId = profile, Collection = "Archive", CompletedAt = _now.AddHours(-2) },
            Project(profile, "DefaultCollection", "Platform", run: true),
            Project(profile, "DefaultCollection", "Payments", change: true),
            Project(profile, "DefaultCollection", "Tooling", commits: 5),
            Project(profile, "DefaultCollection", "Legacy", commits: 2),
            Project(profile, "Archive", "Reporting"),
            // Test cases: the project's own Test Case type, here renamed.
            WorkItems(profile, "DefaultCollection", "Testfall", 40), WorkItems(profile, "DefaultCollection", "Bug", 9));

        var body = await InventoryAsync(profile);
        var totals = body.GetProperty("totals");

        Figure(totals.GetProperty("teamProjects"), "ready", 5);
        Figure(totals.GetProperty("activeTeamProjects"), "ready", 3);
        Figure(totals.GetProperty("buildPipelines"), "ready", 15);
        Figure(totals.GetProperty("releasePipelines"), "ready", 5);
        Figure(totals.GetProperty("repositories"), "ready", 10);
        Figure(totals.GetProperty("testCases"), "ready", 40);
        Assert.Equal(_now.AddHours(-2), totals.GetProperty("teamProjects").GetProperty("asOf").GetDateTimeOffset());
        var archive = body.GetProperty("byCollection").EnumerateArray().Single(row => row.GetProperty("collection").GetString() == "Archive");
        Figure(archive.GetProperty("counts").GetProperty("activeTeamProjects"), "ready", 0);
    }

    [Fact]
    public async Task A_raised_threshold_applies_at_once_to_runs_and_changes_and_to_commits_from_the_next_pass()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            new InventoryScan { ProfileId = profile, Collection = "DefaultCollection", CompletedAt = _now.AddHours(-1) },
            new InventorySetting { ActiveCommitThreshold = 10 },
            Project(profile, "DefaultCollection", "Platform", run: true),
            // Counted up to 5 in the last pass: whether it reaches 10 is unknown until the next pass reads up to 10.
            Project(profile, "DefaultCollection", "Tooling", commits: 5, cap: 5),
            Project(profile, "DefaultCollection", "Busy", commits: 10, cap: 10));

        var body = await InventoryAsync(profile);

        Assert.Equal(10, body.GetProperty("activeCommitThreshold").GetInt32());
        Figure(body.GetProperty("totals").GetProperty("activeTeamProjects"), "ready", 2);
    }

    [Fact]
    public async Task Each_collection_has_its_own_counts_without_the_server_wide_pools()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Ran(profile, "builds", "DefaultCollection"), Ran(profile, "builds", "Archive"),
            Build(profile, "DefaultCollection", 2), Build(profile, "DefaultCollection", 3), Build(profile, "Archive", 4));

        var body = await InventoryAsync(profile);

        var rows = body.GetProperty("byCollection").EnumerateArray().ToList();
        Assert.Equal(["DefaultCollection", "Archive"], rows.Select(row => row.GetProperty("collection").GetString()));
        Figure(rows[0].GetProperty("counts").GetProperty("pipelineRuns30d"), "ready", 2);
        Figure(rows[1].GetProperty("counts").GetProperty("pipelineRuns30d"), "ready", 1);
        Assert.False(rows[0].GetProperty("counts").TryGetProperty("agents", out _));
    }

    [Fact]
    public async Task A_window_not_yet_fully_collected_says_since_when()
    {
        var profile = await ProfileAsync();
        // The builds job looks back 7 days on its first run, so "30 days" covers only those 7 so far.
        await StoreAsync(Ran(profile, "builds", "DefaultCollection"), Ran(profile, "builds", "Archive"), Build(profile, "DefaultCollection", 7));

        var totals = (await InventoryAsync(profile)).GetProperty("totals");

        Assert.Equal(_now.AddDays(-7), totals.GetProperty("pipelineRuns30d").GetProperty("since").GetDateTimeOffset());
    }

    [Fact]
    public async Task An_area_the_account_may_not_read_is_not_permitted()
    {
        var profile = await ProfileAsync();
        await using (var scope = _api.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>();
            var stored = await db.ConnectionProfiles.SingleAsync(candidate => candidate.Id == profile, TestContext.Current.CancellationToken);
            stored.ProbeAreas = [new ProbeArea { Area = "test", Status = "notPermitted" }, new ProbeArea { Area = "build", Status = "available" }];
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var totals = (await InventoryAsync(profile)).GetProperty("totals");

        Figure(totals.GetProperty("testRuns30d"), "notPermitted", null);
        Figure(totals.GetProperty("pipelineRuns30d"), "notCollected", null);
    }

    [Fact]
    public async Task Viewers_may_read_it_and_a_bad_or_unknown_connection_is_refused()
    {
        using var anonymous = _api.Factory.CreateClient();
        using var viewer = Viewer();

        using var signedOut = await anonymous.GetAsync($"/api/ops/overview/inventory?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var unknown = await viewer.GetAsync($"/api/ops/overview/inventory?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var missing = await viewer.GetAsync("/api/ops/overview/inventory", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
    }
}
