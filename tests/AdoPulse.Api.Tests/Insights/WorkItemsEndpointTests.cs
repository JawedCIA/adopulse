using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Insights;

/// <summary>F-040 criterion 3: GET /api/insights/work-items.</summary>
[Trait("Category", "Integration")]
public sealed class WorkItemsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _at = new(2026, 11, 18, 9, 0, 0, TimeSpan.Zero);

    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private HttpClient Viewer() => _api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);

    private async Task<Guid> ProfileAsync(string name = "Prod ADO", params string[] collections)
    {
        using var admin = _api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name,
            kind = "Server",
            baseUrl = "https://ado.example.local/tfs",
            collections = collections.Length == 0 ? ["DefaultCollection"] : collections,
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

    private static WorkItemCount Count(Guid profile, string project, string type, string state, int count) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        Type = type,
        State = state,
        Count = count,
        ComputedAt = _at,
    };

    private static WorkItemStateCategory Category(Guid profile, string project, string type, string state, string category) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        Type = type,
        State = state,
        Category = category,
    };

    private static WorkItemScan Scan(Guid profile, string project, bool complete, int scanned = 0, string source = "wiql") => new()
    {
        Source = source,
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        PassId = Guid.NewGuid(),
        PassStartedAt = _at.AddMinutes(-30),
        PassScanned = scanned,
        FirstPassCompleted = complete,
        LastPassCompletedAt = complete ? _at.AddMinutes(-10) : null,
    };

    private static WorkItemRecord Record(Guid profile, int id, string project) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        ItemId = id,
        Project = project,
        Type = "Task",
        State = "To Do",
        ChangedDate = _at,
    };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    private static List<(string?, int)> Categories(JsonElement element) =>
        [.. element.GetProperty("categories").EnumerateArray().Select(c => (c.GetProperty("category").GetString(), c.GetProperty("count").GetInt32()))];

    private async Task<Guid> SeededAsync()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, "Platform", complete: true), Scan(profile, "Support", complete: true),
            Count(profile, "Platform", "Bug", "New", 3), Count(profile, "Platform", "Bug", "Closed", 5),
            Count(profile, "Platform", "User Story", "Active", 4),
            Count(profile, "Support", "Change Request", "Ready for QA", 2), Count(profile, "Support", "Change Request", "Parked", 1),
            Category(profile, "Platform", "Bug", "New", "Proposed"), Category(profile, "Platform", "Bug", "Closed", "Completed"),
            Category(profile, "Platform", "User Story", "Active", "InProgress"),
            Category(profile, "Support", "Change Request", "Ready for QA", "InProgress"),
            Category(profile, "Support", "Change Request", "Parked", "OnHold"));
        return profile;
    }

    [Fact]
    public async Task Counts_come_by_project_type_and_state_with_categories_and_totals()
    {
        var profile = await SeededAsync();

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}");

        Assert.Equal(15, body.GetProperty("total").GetInt32());
        // Known categories in workflow order, then any other category the server sent.
        Assert.Equal([("Proposed", 3), ("InProgress", 6), ("Completed", 5), ("OnHold", 1)], Categories(body));
        var projects = body.GetProperty("projects").EnumerateArray().ToList();
        Assert.Equal(["Platform", "Support"], projects.Select(p => p.GetProperty("project").GetString()));
        var platform = projects[0];
        Assert.Equal(12, platform.GetProperty("total").GetInt32());
        var bug = platform.GetProperty("types").EnumerateArray().Single(t => t.GetProperty("type").GetString() == "Bug");
        Assert.Equal(8, bug.GetProperty("total").GetInt32());
        Assert.Equal(
            [("New", "Proposed", 3), ("Closed", "Completed", 5)],
            bug.GetProperty("states").EnumerateArray().Select(s => (s.GetProperty("state").GetString(), s.GetProperty("category").GetString(), s.GetProperty("count").GetInt32())));
        Assert.Equal([("Proposed", 3), ("Completed", 5)], Categories(bug));
        Assert.True(body.GetProperty("complete").GetBoolean());
        var freshness = Assert.Single(body.GetProperty("freshness").EnumerateArray());
        Assert.Equal(_at, freshness.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Each_project_says_where_its_counts_came_from_and_the_whole_says_whether_it_is_one_source_or_mixed()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, "Platform", complete: true, source: "analytics"), Scan(profile, "Support", complete: true),
            Count(profile, "Platform", "Bug", "New", 3), Count(profile, "Support", "Bug", "New", 1));

        var mixed = await GetAsync($"/api/insights/work-items?connectionId={profile}");
        var one = await GetAsync($"/api/insights/work-items?connectionId={profile}&project=Platform");

        Assert.Equal(
            [("Platform", "analytics"), ("Support", "wiql")],
            mixed.GetProperty("projects").EnumerateArray().Select(p => (p.GetProperty("project").GetString(), p.GetProperty("source").GetString())));
        Assert.Equal("mixed", mixed.GetProperty("source").GetString());
        Assert.Equal("analytics", one.GetProperty("source").GetString());
    }

    [Fact]
    public async Task A_state_without_a_known_category_is_counted_as_unknown()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, "Platform", complete: true), Count(profile, "Platform", "Bug", "Triage", 2));

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}");

        Assert.Equal([("Unknown", 2)], Categories(body));
    }

    [Fact]
    public async Task The_project_filter_narrows_the_counts_and_the_project_list_offers_every_project()
    {
        var profile = await SeededAsync();

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}&project=support");

        Assert.Equal(3, body.GetProperty("total").GetInt32());
        Assert.Equal(["Support"], body.GetProperty("projects").EnumerateArray().Select(p => p.GetProperty("project").GetString()));
        Assert.Equal(["Platform", "Support"], body.GetProperty("projectNames").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task An_unfinished_first_pass_is_reported_as_counting_with_items_read_so_far()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile, "Platform", complete: true), Scan(profile, "Huge", complete: false, scanned: 40_000),
            Count(profile, "Platform", "Bug", "New", 3), Record(profile, 1, "Huge"), Record(profile, 2, "Huge"));

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}");

        Assert.False(body.GetProperty("complete").GetBoolean());
        Assert.Equal(40_000, body.GetProperty("scanned").GetInt32());
        var huge = body.GetProperty("projects").EnumerateArray().Single(p => p.GetProperty("project").GetString() == "Huge");
        Assert.False(huge.GetProperty("complete").GetBoolean());
    }

    [Fact]
    public async Task A_connection_never_collected_has_no_projects_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}");

        Assert.Empty(body.GetProperty("projects").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("source").ValueKind);
    }

    [Fact]
    public async Task Collected_with_no_work_items_has_an_as_of_time()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile, "Empty", complete: true));

        var body = await GetAsync($"/api/insights/work-items?connectionId={profile}");

        Assert.Equal(0, body.GetProperty("total").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Fact]
    public async Task Bad_input_is_a_field_error_and_an_unknown_connection_is_404()
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var missing = await client.GetAsync("/api/insights/work-items", TestContext.Current.CancellationToken);
        using var unknownCollection = await client.GetAsync($"/api/insights/work-items?connectionId={profile}&collection=Nope", TestContext.Current.CancellationToken);
        using var unknown = await client.GetAsync($"/api/insights/work-items?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownCollection.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Viewers_may_read_with_an_etag_and_anonymous_requests_are_refused()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var read = await viewer.GetAsync($"/api/insights/work-items?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/work-items?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
