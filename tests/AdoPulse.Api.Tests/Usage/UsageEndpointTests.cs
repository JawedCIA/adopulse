using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Usage;

/// <summary>F-050 criteria 2 and 3: GET /api/usage (counts, Viewer) and GET /api/admin/usage/people (names, Admin).</summary>
[Trait("Category", "Integration")]
public sealed class UsageEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 21, 12, 30, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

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

    private static DateTimeOffset Hour(double hoursAgo)
    {
        var at = _now.AddHours(-hoursAgo);
        return new DateTimeOffset(at.Year, at.Month, at.Day, at.Hour, 0, 0, TimeSpan.Zero);
    }

    private static UserActivity Did(Guid profile, string person, string kind, double hoursAgo, int count = 1, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        Hour = Hour(hoursAgo),
        Kind = kind,
        PersonId = $"id-{person}",
        DisplayName = $"{person} Person",
        Account = $@"FABRIKAM\{person}",
        Count = count,
    };

    private static UsageScan Scan(Guid profile) => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = "Platform",
        Kind = UserActivity.WorkItem,
        Since = _now.AddMinutes(-3),
        ReadAt = _now.AddMinutes(-3),
    };

    private static object[] Sample(Guid profile) =>
    [
        Scan(profile),
        Did(profile, "ann", UserActivity.WorkItem, 2, count: 3), Did(profile, "ann", UserActivity.Push, 2),
        Did(profile, "bob", UserActivity.Build, 72), Did(profile, "bob", UserActivity.Push, 73, count: 2),
        Did(profile, "cat", UserActivity.PullRequest, 240, project: "Payments"),
    ];

    private static async Task<JsonElement> GetAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task Viewers_get_people_counts_per_day_and_kind_and_the_busiest_hour()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Sample(profile));
        using var viewer = Viewer();

        var body = await GetAsync(viewer, $"/api/usage?connectionId={profile}");

        Assert.Equal("7d", body.GetProperty("window").GetString());
        Assert.Equal((1, 2, 3), (body.GetProperty("activeLast24Hours").GetInt32(), body.GetProperty("activeLast7Days").GetInt32(),
            body.GetProperty("activeLast30Days").GetInt32()));
        var days = body.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(7, days.Count);
        Assert.Equal(("2026-11-21", 1), (days[^1].GetProperty("date").GetString(), days[^1].GetProperty("people").GetInt32()));
        Assert.Equal(
            [("workItem", 1, 3), ("build", 1, 1), ("pullRequest", 0, 0), ("push", 2, 3)],
            body.GetProperty("kinds").EnumerateArray().Select(kind => (kind.GetProperty("kind").GetString(), kind.GetProperty("people").GetInt32(),
                kind.GetProperty("actions").GetInt32())));
        var busiest = body.GetProperty("busiestHour");
        // Ann's hour: one person either way, but more actions.
        Assert.Equal((Hour(2), 1, 4), (busiest.GetProperty("start").GetDateTimeOffset(), busiest.GetProperty("people").GetInt32(),
            busiest.GetProperty("actions").GetInt32()));
        Assert.Equal(_now.AddMinutes(-3), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
        Assert.Equal(["Payments", "Platform"], body.GetProperty("projects").EnumerateArray().Select(project => project.GetString()));
    }

    [Fact]
    public async Task With_as_many_people_in_two_hours_the_busier_one_wins_even_if_it_is_older()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Scan(profile), Did(profile, "ann", UserActivity.Push, 30, count: 9), Did(profile, "bob", UserActivity.Push, 2));
        using var viewer = Viewer();

        var busiest = (await GetAsync(viewer, $"/api/usage?connectionId={profile}")).GetProperty("busiestHour");

        Assert.Equal((Hour(30), 9), (busiest.GetProperty("start").GetDateTimeOffset(), busiest.GetProperty("actions").GetInt32()));
    }

    [Fact]
    public async Task The_counts_never_carry_a_name_an_account_or_an_id()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Sample(profile));
        using var viewer = Viewer();

        using var response = await viewer.GetAsync($"/api/usage?connectionId={profile}&window=30d", TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);

        Assert.DoesNotContain("Person", text, StringComparison.Ordinal);
        Assert.DoesNotContain("FABRIKAM", text, StringComparison.Ordinal);
        Assert.DoesNotContain("id-ann", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_30_day_window_and_the_project_filter_narrow_the_counts()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Sample(profile));
        using var viewer = Viewer();

        var month = await GetAsync(viewer, $"/api/usage?connectionId={profile}&window=30d");
        var payments = await GetAsync(viewer, $"/api/usage?connectionId={profile}&window=30d&project=payments");

        Assert.Equal(30, month.GetProperty("days").GetArrayLength());
        Assert.Equal(1, month.GetProperty("kinds").EnumerateArray().Single(kind => kind.GetProperty("kind").GetString() == "pullRequest").GetProperty("people").GetInt32());
        Assert.Equal((0, 1), (payments.GetProperty("activeLast7Days").GetInt32(), payments.GetProperty("activeLast30Days").GetInt32()));
    }

    [Fact]
    public async Task Admins_get_each_person_busiest_first_with_actions_per_kind_and_the_servers_activity_log()
    {
        var profile = await ProfileAsync();
        await StoreAsync(Sample(profile));
        using var admin = _api.AdminClient();

        var body = await GetAsync(admin, $"/api/admin/usage/people?connectionId={profile}");

        Assert.Equal("https://ado.example.local/tfs/_oi/", body.GetProperty("activityLogUrl").GetString());
        Assert.False(body.GetProperty("truncated").GetBoolean());
        var people = body.GetProperty("people").EnumerateArray().ToList();
        Assert.Equal(["ann Person", "bob Person"], people.Select(person => person.GetProperty("displayName").GetString()));
        var ann = people[0];
        Assert.Equal((@"FABRIKAM\ann", 4, Hour(2)), (ann.GetProperty("account").GetString(), ann.GetProperty("actions").GetInt32(), ann.GetProperty("lastActive").GetDateTimeOffset()));
        var kinds = ann.GetProperty("byKind");
        Assert.Equal((3, 0, 0, 1), (kinds.GetProperty("workItem").GetInt32(), kinds.GetProperty("build").GetInt32(),
            kinds.GetProperty("pullRequest").GetInt32(), kinds.GetProperty("push").GetInt32()));
    }

    [Fact]
    public async Task The_people_list_stops_at_500()
    {
        var profile = await ProfileAsync();
        await StoreAsync([.. Enumerable.Range(1, 501).Select(n => Did(profile, $"p{n:000}", UserActivity.Push, 1, count: n))]);
        using var admin = _api.AdminClient();

        var body = await GetAsync(admin, $"/api/admin/usage/people?connectionId={profile}");

        Assert.True(body.GetProperty("truncated").GetBoolean());
        Assert.Equal(500, body.GetProperty("people").GetArrayLength());
        Assert.Equal(501, body.GetProperty("people")[0].GetProperty("actions").GetInt32());
    }

    [Fact]
    public async Task Names_are_for_admins_only()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var refused = await viewer.GetAsync($"/api/admin/usage/people?connectionId={profile}", TestContext.Current.CancellationToken);
        using var signedOut = await anonymous.GetAsync($"/api/admin/usage/people?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    [Theory]
    [InlineData("/api/usage", "window=24h", "window")]
    [InlineData("/api/usage", "collection=Nope", "collection")]
    [InlineData("/api/admin/usage/people", "window=1d", "window")]
    public async Task Bad_input_is_a_field_error(string path, string query, string field)
    {
        var profile = await ProfileAsync();
        using var admin = _api.AdminClient();

        using var response = await admin.GetAsync($"{path}?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/usage?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/usage?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/usage?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
