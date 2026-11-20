using System.Net;
using System.Text.Json;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.Data;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Insights;

/// <summary>F-041 criterion 2 and F-045 criterion 2: GET /api/insights/attachments.</summary>
[Trait("Category", "Integration")]
public sealed class AttachmentsEndpointTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] _collections = ["DefaultCollection"];

    private readonly TestApi _api = new(testServices: services => services.AddSingleton<TimeProvider>(new TestClock(_now)));

    private int _nextKey;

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

    private static AttachmentScan Scan(Guid profile, string project = "Platform") => new()
    {
        ProfileId = profile,
        Collection = "DefaultCollection",
        Project = project,
        ChangedSince = _now.AddMinutes(-5),
        ReadAt = _now.AddMinutes(-3),
    };

    private AttachmentRecord File(Guid profile, int workItem, double daysAgo, long size, string type = "Bug", bool testCase = false,
        string name = "screen.png", string project = "Platform", string title = "Login fails", string? realType = null, bool mismatch = false) => new()
        {
            RealType = realType,
            NameMismatch = mismatch,
            ProfileId = profile,
            Collection = "DefaultCollection",
            AttachmentKey = $"key-{++_nextKey}",
            WorkItemId = workItem,
            Project = project,
            Type = type,
            IsTestCase = testCase,
            Title = title,
            FileName = name,
            Size = size,
            AttachedDate = _now.AddDays(-daysAgo),
        };

    private async Task<JsonElement> GetAsync(string url)
    {
        using var client = Viewer();
        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
    }

    [Fact]
    public async Task The_last_7_days_by_default_with_totals_per_type_and_per_day()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            File(profile, 1, 1, 100), File(profile, 1, 2, 300),
            File(profile, 2, 1.5, 1000, type: "Test Case", testCase: true, name: "results.trx"),
            File(profile, 2, 1.6, 24, type: "Test Case", testCase: true, name: "log.txt"),
            File(profile, 3, 10, 5000));

        var body = await GetAsync($"/api/insights/attachments?connectionId={profile}");

        Assert.Equal("7d", body.GetProperty("window").GetString());
        var summary = body.GetProperty("summary");
        // Two files on one test case: one test case with new attachments.
        Assert.Equal((4, 1424L, 2, 1), (summary.GetProperty("attachments").GetInt32(), summary.GetProperty("bytes").GetInt64(),
            summary.GetProperty("workItems").GetInt32(), summary.GetProperty("testCases").GetInt32()));
        Assert.Equal(
            [("Test Case", true, 2, 1024L), ("Bug", false, 2, 400L)],
            body.GetProperty("types").EnumerateArray().Select(t => (t.GetProperty("type").GetString(), t.GetProperty("isTestCase").GetBoolean(),
                t.GetProperty("attachments").GetInt32(), t.GetProperty("bytes").GetInt64())));
        var days = body.GetProperty("days").EnumerateArray().ToList();
        Assert.Equal(7, days.Count);
        Assert.Equal("2026-11-20", days[^1].GetProperty("date").GetString());
        Assert.Equal((2, 1100L), (days.Single(day => day.GetProperty("date").GetString() == "2026-11-19").GetProperty("attachments").GetInt32(),
            days.Single(day => day.GetProperty("date").GetString() == "2026-11-19").GetProperty("bytes").GetInt64()));
        Assert.Equal(_now.AddMinutes(-3), Assert.Single(body.GetProperty("freshness").EnumerateArray()).GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task Recent_work_items_come_newest_attach_first_with_their_files_and_a_link()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            File(profile, 7, 4, 5, name: "zeroth.log"),
            File(profile, 7, 3, 10, name: "first.log"), File(profile, 7, 1, 20, name: "second.png"), File(profile, 7, 2, 30, name: "<b>third</b>.txt"),
            File(profile, 9, 0.5, 40, type: "Test Case", testCase: true, title: "Checkout works"));

        var recent = (await GetAsync($"/api/insights/attachments?connectionId={profile}")).GetProperty("recent").EnumerateArray().ToList();

        Assert.Equal([9, 7], recent.Select(item => item.GetProperty("workItemId").GetInt32()));
        var seven = recent[1];
        // Four files: the count covers all, the names only the three newest.
        Assert.Equal(("Bug", "Login fails", 4, 65L, _now.AddDays(-1)), (seven.GetProperty("type").GetString(), seven.GetProperty("title").GetString(),
            seven.GetProperty("attachments").GetInt32(), seven.GetProperty("bytes").GetInt64(), seven.GetProperty("lastAttached").GetDateTimeOffset()));
        Assert.Equal(["second.png", "<b>third</b>.txt", "first.log"], seven.GetProperty("files").EnumerateArray().Select(file => file.GetProperty("name").GetString()));
        Assert.Equal("https://ado.example.local/tfs/DefaultCollection/Platform/_workitems/edit/7", seven.GetProperty("url").GetString());
    }

    [Fact]
    public async Task The_30_day_window_test_case_switch_and_project_filter_narrow_everything()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile), Scan(profile, "Payments"),
            File(profile, 1, 1, 100), File(profile, 2, 20, 200, type: "Test Case", testCase: true),
            File(profile, 3, 2, 300, project: "Payments"));

        var month = await GetAsync($"/api/insights/attachments?connectionId={profile}&window=30d");
        var testCases = await GetAsync($"/api/insights/attachments?connectionId={profile}&window=30d&testCases=true");
        var payments = await GetAsync($"/api/insights/attachments?connectionId={profile}&project=payments");

        Assert.Equal(3, month.GetProperty("summary").GetProperty("attachments").GetInt32());
        Assert.Equal(30, month.GetProperty("days").GetArrayLength());
        Assert.Equal([2], testCases.GetProperty("recent").EnumerateArray().Select(item => item.GetProperty("workItemId").GetInt32()));
        Assert.Equal(1, testCases.GetProperty("summary").GetProperty("attachments").GetInt32());
        Assert.Equal([3], payments.GetProperty("recent").EnumerateArray().Select(item => item.GetProperty("workItemId").GetInt32()));
        Assert.Equal(["Payments", "Platform"], payments.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
    }

    [Fact]
    public async Task Files_carry_their_real_type_and_a_mismatched_one_comes_first_with_its_reason()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            File(profile, 7, 1, 10, name: "second.png", realType: "png"),
            File(profile, 7, 5, 10, name: "notes.txt", realType: "windowsExecutable", mismatch: true),
            File(profile, 7, 3, 10, name: "first.log"),
            File(profile, 7, 4, 10, name: "zeroth.log", realType: "text"),
            File(profile, 8, 2, 10, name: "diagram.png", realType: "zip", mismatch: true, project: "Payments"),
            File(profile, 9, 2, 10, name: "data.json", realType: "text"));

        var body = await GetAsync($"/api/insights/attachments?connectionId={profile}");

        var summary = body.GetProperty("summary");
        Assert.Equal((2, 1), (summary.GetProperty("mismatches").GetInt32(), summary.GetProperty("unchecked").GetInt32()));
        var seven = body.GetProperty("recent").EnumerateArray().Single(item => item.GetProperty("workItemId").GetInt32() == 7);
        Assert.Equal(1, seven.GetProperty("mismatches").GetInt32());
        Assert.Equal(
            [
                ("notes.txt", "windowsExecutable", "Windows executable", "Named .txt, but the content is a Windows executable."),
                ("second.png", "png", "PNG image", null),
                ("first.log", null, null, null),
            ],
            seven.GetProperty("files").EnumerateArray().Select(file => (file.GetProperty("name").GetString(), file.GetProperty("realType").GetString(),
                file.GetProperty("realTypeName").GetString(), file.GetProperty("mismatch").GetString())));
    }

    [Fact]
    public async Task Mismatches_only_keeps_just_the_files_whose_name_does_not_fit()
    {
        var profile = await ProfileAsync();
        await StoreAsync(
            Scan(profile),
            File(profile, 7, 1, 10, name: "second.png", realType: "png"),
            File(profile, 7, 5, 30, name: "notes.txt", realType: "windowsExecutable", mismatch: true),
            File(profile, 9, 2, 10, name: "data.json", realType: "text"));

        var body = await GetAsync($"/api/insights/attachments?connectionId={profile}&mismatches=true");
        var all = await GetAsync($"/api/insights/attachments?connectionId={profile}&mismatches=false");

        var summary = body.GetProperty("summary");
        Assert.Equal((1, 30L, 1), (summary.GetProperty("attachments").GetInt32(), summary.GetProperty("bytes").GetInt64(), summary.GetProperty("mismatches").GetInt32()));
        var item = Assert.Single(body.GetProperty("recent").EnumerateArray());
        Assert.Equal(["notes.txt"], item.GetProperty("files").EnumerateArray().Select(file => file.GetProperty("name").GetString()));
        Assert.Equal(3, all.GetProperty("summary").GetProperty("attachments").GetInt32());
    }

    [Fact]
    public async Task A_connection_never_collected_has_nothing_and_no_as_of()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/insights/attachments?connectionId={profile}");

        Assert.Equal(0, body.GetProperty("summary").GetProperty("attachments").GetInt32());
        Assert.Empty(body.GetProperty("recent").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("freshness")[0].GetProperty("asOf").ValueKind);
    }

    [Theory]
    [InlineData("window=24h", "window")]
    [InlineData("testCases=maybe", "testCases")]
    [InlineData("mismatches=yes", "mismatches")]
    [InlineData("collection=Nope", "collection")]
    public async Task Bad_input_is_a_field_error(string query, string field)
    {
        var profile = await ProfileAsync();
        using var client = Viewer();

        using var response = await client.GetAsync($"/api/insights/attachments?connectionId={profile}&{query}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains($"\"{field}\"", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_connection_is_404_anonymous_is_refused_and_viewers_get_an_etag()
    {
        var profile = await ProfileAsync();
        using var viewer = Viewer();
        using var anonymous = _api.Factory.CreateClient();

        using var unknown = await viewer.GetAsync($"/api/insights/attachments?connectionId={Guid.NewGuid()}", TestContext.Current.CancellationToken);
        using var read = await viewer.GetAsync($"/api/insights/attachments?connectionId={profile}", TestContext.Current.CancellationToken);
        using var refused = await anonymous.GetAsync($"/api/insights/attachments?connectionId={profile}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
    }
}
