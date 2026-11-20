using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Insights;

/// <summary>F-043 criterion 2: GET /api/insights/pull-requests.</summary>
[Trait("Category", "Integration")]
public sealed class PullRequestsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    private int _nextId = 100;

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
            collections = _collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = "example-pat-for-tests-only",
        });
        return profile.Id;
    }

    private static readonly string[] _collections = ["DefaultCollection"];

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

    private static PullRequestScan Scan(Guid profile, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        ClosedReadThrough = _now.AddDays(-30),
        ReadAt = _now.AddMinutes(-2),
    };

    private PullRequestRecord Open(Guid profile, double ageDays, int approvals = 0, int rejections = 0, int waiting = 0, bool draft = false,
        string merge = "succeeded", string repository = "Platform-api", string project = "Platform", string title = "Add retry") => new()
        {
            ProfileId = profile,
            Collection = "DefaultCollection",
            PullRequestId = ++_nextId,
            Project = project,
            Repository = repository,
            TargetBranch = "refs/heads/main",
            Status = "active",
            Title = title,
            IsDraft = draft,
            MergeStatus = merge,
            CreatedDate = _now.AddDays(-ageDays),
            Approvals = approvals,
            Rejections = rejections,
            WaitingForAuthor = waiting,
            SeenAt = _now,
        };

    private PullRequestRecord Closed(Guid profile, string status, double createdDaysAgo, double hoursOpen, string repository = "Platform-api", string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        PullRequestId = ++_nextId,
        Project = project,
        Repository = repository,
        TargetBranch = "refs/heads/main",
        Status = status,
        Title = "Done",
        MergeStatus = "succeeded",
        CreatedDate = _now.AddDays(-createdDaysAgo),
        ClosedDate = _now.AddDays(-createdDaysAgo).AddHours(hoursOpen),
        SeenAt = _now,
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task Open_pull_requests_by_age_with_attention_counts_and_drafts_kept_apart()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            Open(profile, 0.5), Open(profile, 2, approvals: 1), Open(profile, 5, rejections: 1), Open(profile, 10, waiting: 1, merge: "conflicts"),
            Open(profile, 40), Open(profile, 60, draft: true, merge: "conflicts"));

        var open = (await GetAsync($"/api/insights/pull-requests?connectionId={profile}")).GetProperty("open");

        Assert.Equal((5, 1), (open.GetProperty("total").GetInt32(), open.GetProperty("drafts").GetInt32()));
        Assert.Equal(
            [("under1d", 1), ("1to3d", 1), ("3to7d", 1), ("7to30d", 1), ("over30d", 1)],
            open.GetProperty("ages").EnumerateArray().Select(age => (age.GetProperty("bucket").GetString(), age.GetProperty("count").GetInt32())));
        // Drafts never need attention: the draft with conflicts is not counted.
        Assert.Equal((1, 2, 2), (open.GetProperty("conflicts").GetInt32(), open.GetProperty("waitingOnReviewers").GetInt32(), open.GetProperty("changesRequested").GetInt32()));
    }

    [Fact]
    public async Task An_age_on_a_range_edge_belongs_to_the_older_range()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile), Open(profile, 1), Open(profile, 3), Open(profile, 7), Open(profile, 30));

        var ages = (await GetAsync($"/api/insights/pull-requests?connectionId={profile}")).GetProperty("open").GetProperty("ages");

        Assert.Equal(
            [("under1d", 0), ("1to3d", 1), ("3to7d", 1), ("7to30d", 1), ("over30d", 1)],
            ages.EnumerateArray().Select(age => (age.GetProperty("bucket").GetString(), age.GetProperty("count").GetInt32())));
    }

    [Fact]
    public async Task The_90th_percentile_is_the_nearest_rank_value()
    {
        var profile = await ProfileAsync();
        await StoreAsync([Scan(profile), .. Enumerable.Range(1, 10).Select(hours => Closed(profile, "completed", 2, hours))]);

        var closed = (await GetAsync($"/api/insights/pull-requests?connectionId={profile}")).GetProperty("closed");

        // Ten values: the 90th percentile is the 9th (9 hours), not the largest.
        Assert.Equal((5.5, 9d), (closed.GetProperty("medianHoursToComplete").GetDouble(), closed.GetProperty("p90HoursToComplete").GetDouble()));
    }

    [Fact]
    public async Task Closed_in_the_window_with_median_and_90th_percentile_time_to_complete()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            Closed(profile, "completed", 2, 2), Closed(profile, "completed", 3, 4), Closed(profile, "completed", 4, 6), Closed(profile, "completed", 5, 100),
            Closed(profile, "abandoned", 2, 10), Closed(profile, "completed", 20, 10));

        var week = (await GetAsync($"/api/insights/pull-requests?connectionId={profile}")).GetProperty("closed");
        var month = (await GetAsync($"/api/insights/pull-requests?connectionId={profile}&window=30d")).GetProperty("closed");

        Assert.Equal((4, 1), (week.GetProperty("completed").GetInt32(), week.GetProperty("abandoned").GetInt32()));
        Assert.Equal(5d, week.GetProperty("medianHoursToComplete").GetDouble());
        Assert.Equal(100d, week.GetProperty("p90HoursToComplete").GetDouble());
        Assert.Equal(5, month.GetProperty("completed").GetInt32());
    }

    [Fact]
    public async Task Each_repository_has_its_open_oldest_and_median_and_the_oldest_list_links_to_each()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            Open(profile, 9, repository: "Platform-web", title: "Old & <b>bold</b>"), Open(profile, 1, repository: "Platform-web"),
            Open(profile, 3), Open(profile, 50, draft: true),
            Closed(profile, "completed", 2, 8, repository: "Platform-web"));

        var body = await GetAsync($"/api/insights/pull-requests?connectionId={profile}");

        Assert.Equal(
            [("Platform-api", 1, 3d, (double?)null), ("Platform-web", 2, 9d, 8d)],
            body.GetProperty("repositories").EnumerateArray().Select(r => (r.GetProperty("repository").GetString(), r.GetProperty("open").GetInt32(),
                Math.Round(r.GetProperty("oldestOpenDays").GetDouble(), 3), r.GetProperty("medianHoursToComplete").ValueKind == JsonValueKind.Null ? null : (double?)r.GetProperty("medianHoursToComplete").GetDouble())));
        var oldest = body.GetProperty("oldest").EnumerateArray().ToList();
        // Drafts are left out of the oldest list.
        Assert.Equal(["Old & <b>bold</b>", "Add retry", "Add retry"], oldest.Select(pr => pr.GetProperty("title").GetString()));
        var first = oldest[0];
        Assert.Equal(
            $"https://ado.example.local/tfs/DefaultCollection/Platform/_git/Platform-web/pullrequest/{first.GetProperty("pullRequestId").GetInt32()}",
            first.GetProperty("url").GetString());
        Assert.Equal(9d, Math.Round(first.GetProperty("ageDays").GetDouble(), 3));
        Assert.Equal(_now.AddMinutes(-2), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Filters_narrow_by_project_and_repository_and_the_lists_offer_every_choice()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile), Scan(profile, "Payments"),
            Open(profile, 1), Open(profile, 2, repository: "Platform-web"), Open(profile, 3, repository: "Payments", project: "Payments"));

        var byProject = await GetAsync($"/api/insights/pull-requests?connectionId={profile}&project=payments");
        var byRepository = await GetAsync($"/api/insights/pull-requests?connectionId={profile}&repository=platform-web");

        Assert.Equal(1, byProject.GetProperty("open").GetProperty("total").GetInt32());
        Assert.Equal(["Platform-web"], byRepository.GetProperty("oldest").EnumerateArray().Select(pr => pr.GetProperty("repository").GetString()));
        Assert.Equal(["Payments", "Platform"], byRepository.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(
            [("Payments", "Payments"), ("Platform", "Platform-api"), ("Platform", "Platform-web")],
            byRepository.GetProperty("repositoryChoices").EnumerateArray().Select(r => (r.GetProperty("project").GetString(), r.GetProperty("repository").GetString())));
    }

    [Fact]
    public async Task A_connection_never_collected_has_nothing_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/insights/pull-requests?connectionId={profile}");

        Assert.Equal(0, body.GetProperty("open").GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("closed").GetProperty("medianHoursToComplete").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Theory]
    [InlineData("window=24h", "window")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/insights/pull-requests?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/insights/pull-requests?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/insights/pull-requests?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/pull-requests?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
