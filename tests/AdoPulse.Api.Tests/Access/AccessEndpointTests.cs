extern alias MockAdo;
using System.Net;
using System.Text.Json;
using AdoPulse.Api.Connections;
using AdoPulse.Api.Tests.Connections;
using AdoPulse.AzureDevOps;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MockAdo::AdoPulse.MockAdo;

namespace AdoPulse.Api.Tests.Access;

/// <summary>F-052 criteria 1 to 3: GET /api/admin/access/project and /api/admin/access/person, read live from the mock.</summary>
[Trait("Category", "Integration")]
public sealed class AccessEndpointTests : IAsyncLifetime
{
    private const string Pat = "example-pat-for-access-tests";
    private static readonly string[] _collections = ["DefaultCollection"];

    private WebApplication? _mock;
    private Uri _mockUrl = new("http://127.0.0.1/");
    private TestApi? _api;
    private readonly ToMock _ado = new();
    private readonly CapturingLogger _logs = new();
    private HttpStatusCode? _identityStatus;

    private TestApi Api => _api!;

    /// <summary>Sends a connection's requests for https://ado.example.local to the mock, counting them; can refuse identity reads.</summary>
    private sealed class ToMock : IAdoTransportProvider
    {
        public Func<Uri>? Target { get; set; }
        public Func<HttpStatusCode?>? IdentityStatus { get; set; }
        public int Requests;

        public HttpMessageHandler? Create(AdoConnection connection) => new Rewrite(this);

        private sealed class Rewrite(ToMock owner) : DelegatingHandler(new SocketsHttpHandler())
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref owner.Requests);
                if (owner.IdentityStatus?.Invoke() is { } status && request.RequestUri!.AbsolutePath.Contains("/_apis/identities", StringComparison.Ordinal))
                {
                    return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent("{\"message\":\"refused\"}") });
                }
                var target = owner.Target!();
                request.RequestUri = new UriBuilder(request.RequestUri!) { Scheme = target.Scheme, Host = target.Host, Port = target.Port }.Uri;
                return base.SendAsync(request, cancellationToken);
            }
        }
    }

    public async ValueTask InitializeAsync()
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
            ["MockAdo:AdminKey"] = "example-admin-key-for-access-tests",
            ["MockAdo:Scenario"] = "default",
        });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        MockHost.ConfigureServices(builder);
        _mock = builder.Build();
        MockHost.ConfigurePipeline(_mock);
        await _mock.StartAsync(TestContext.Current.CancellationToken);
        _mockUrl = new Uri(_mock.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single() + "/");
        _ado.Target = () => _mockUrl;
        _ado.IdentityStatus = () => _identityStatus;
        _api = new TestApi(new Dictionary<string, string?> { ["RateLimiting:AccessPermitLimit"] = "5" },
            testServices: services =>
            {
                services.AddSingleton<IAdoTransportProvider>(_ado);
                services.AddSingleton<Microsoft.Extensions.Logging.ILoggerProvider>(_logs);
            });
    }

    public async ValueTask DisposeAsync()
    {
        _api?.Dispose();
        if (_mock is not null)
        {
            await _mock.StopAsync(TestContext.Current.CancellationToken);
            await _mock.DisposeAsync();
        }
    }

    private async Task<Guid> ProfileAsync()
    {
        using var admin = Api.AdminClient();
        var profile = await ConnectionApi.CreateAsync(admin, new
        {
            name = "Mock ADO",
            kind = "Server",
            baseUrl = "https://ado.example.local",
            collections = _collections,
            apiVersion = "7.0",
            authMode = "Pat",
            secret = Pat,
        });
        return profile.Id;
    }

    private async Task<JsonElement> GetAsync(string url)
    {
        using var admin = Api.AdminClient();
        using var response = await admin.GetAsync(url, TestContext.Current.CancellationToken);
        var text = await TestApi.BodyAsync(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    [Fact]
    public async Task A_project_shows_its_groups_their_members_by_kind_and_its_teams()
    {
        var profile = await ProfileAsync();

        var body = await GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform");

        var groups = body.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(
            [("Readers", "Reader", false), ("Contributors", "Contributor", false), ("Project Administrators", "Project Administrator", false),
             ("Build Administrators", "Build Administrator", false), ("Release Approvers", "Custom", true)],
            groups.Select(group => (group.GetProperty("name").GetString(), group.GetProperty("access").GetString(), group.GetProperty("custom").GetBoolean())));
        var contributors = groups[1];
        Assert.Equal(
            [(@"[Platform]\Platform Team", "azureDevOpsGroup"), (@"MOCK\App-Devs", "adGroup")],
            contributors.GetProperty("members").EnumerateArray().Select(member => (member.GetProperty("account").GetString(), member.GetProperty("kind").GetString())).Order());
        // Users 1 to 6, the Leads (10 to 12), and the team's users 1 and 2: nine people.
        Assert.Equal(9, contributors.GetProperty("people").GetInt32());
        // An AD group opens one level: its own direct members, users and nested AD groups.
        var devs = contributors.GetProperty("members").EnumerateArray().Single(member => member.GetProperty("kind").GetString() == "adGroup");
        Assert.Equal([@"MOCK\Leads", @"MOCK\user01", @"MOCK\user02", @"MOCK\user03", @"MOCK\user04", @"MOCK\user05", @"MOCK\user06"],
            devs.GetProperty("members").EnumerateArray().Select(member => member.GetProperty("account").GetString()).Order());
        Assert.Equal(JsonValueKind.Null, contributors.GetProperty("members").EnumerateArray().Single(member => member.GetProperty("kind").GetString() == "azureDevOpsGroup")
            .GetProperty("members").ValueKind);
        Assert.Equal((@"MOCK\user11", "user"), (groups[3].GetProperty("members")[0].GetProperty("account").GetString(), groups[3].GetProperty("members")[0].GetProperty("kind").GetString()));
        var team = Assert.Single(body.GetProperty("teams").EnumerateArray());
        Assert.Equal(("Platform Team", 2), (team.GetProperty("name").GetString(), team.GetProperty("members").GetArrayLength()));
        Assert.Single(team.GetProperty("members").EnumerateArray(), member => member.GetProperty("isTeamAdmin").GetBoolean());
        Assert.True(body.GetProperty("customGroupsListed").GetBoolean());
    }

    [Fact]
    public async Task The_projects_of_a_collection_are_listed_for_the_pickers()
    {
        var profile = await ProfileAsync();
        using var admin = Api.AdminClient();

        var body = await GetAsync($"/api/admin/access/projects?connectionId={profile}");
        using var wrong = await admin.GetAsync($"/api/admin/access/projects?connectionId={profile}&collection=Nope", TestContext.Current.CancellationToken);

        Assert.Equal(["DefaultCollection"], body.GetProperty("collections").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal("DefaultCollection", body.GetProperty("collection").GetString());
        Assert.Equal(["Payments", "Platform", "Portal"], body.GetProperty("projects").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
    }

    [Fact]
    public async Task A_search_finds_people_and_ad_groups_but_not_azure_devops_groups()
    {
        var profile = await ProfileAsync();

        var people = await GetAsync($"/api/admin/access/person?connectionId={profile}&search={Uri.EscapeDataString("Mock User 1")}");
        var group = await GetAsync($"/api/admin/access/person?connectionId={profile}&search=App-Devs");
        var none = await GetAsync($"/api/admin/access/person?connectionId={profile}&search=Contributors");

        // "Mock User 1" is part of users 10 to 12 only (user 01 reads "Mock User 01").
        Assert.Equal(["Mock User 10", "Mock User 11", "Mock User 12"],
            people.GetProperty("matches").EnumerateArray().Select(match => match.GetProperty("name").GetString()).Order());
        var devs = Assert.Single(group.GetProperty("matches").EnumerateArray());
        Assert.Equal((@"MOCK\App-Devs", "adGroup"), (devs.GetProperty("account").GetString(), devs.GetProperty("kind").GetString()));
        Assert.Empty(none.GetProperty("matches").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, people.GetProperty("access").ValueKind);
    }

    [Fact]
    public async Task A_star_is_a_wildcard_removed_before_the_search_and_a_star_alone_is_a_field_error()
    {
        var profile = await ProfileAsync();
        using var admin = Api.AdminClient();

        var starred = await GetAsync($"/api/admin/access/person?connectionId={profile}&search={Uri.EscapeDataString(@"MOCK\user0*")}");
        using var onlyStars = await admin.GetAsync($"/api/admin/access/person?connectionId={profile}&search=**", TestContext.Current.CancellationToken);

        Assert.Equal(9, starred.GetProperty("matches").GetArrayLength());
        Assert.Equal(HttpStatusCode.BadRequest, onlyStars.StatusCode);
        Assert.Contains("\"search\"", await TestApi.BodyAsync(onlyStars), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refused_credentials_are_told_apart_from_a_missing_permission()
    {
        var profile = await ProfileAsync();
        _identityStatus = HttpStatusCode.Unauthorized;
        using var admin = Api.AdminClient();

        using var response = await admin.GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = System.Text.Json.JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
        Assert.Equal("urn:adopulse:problem:ado-credentials-refused", problem.GetProperty("type").GetString());
        Assert.Contains("Test connection", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_persons_access_lists_each_project_the_kind_and_the_path_through_groups()
    {
        var profile = await ProfileAsync();
        var match = (await GetAsync($"/api/admin/access/person?connectionId={profile}&search={Uri.EscapeDataString(@"MOCK\user10")}")).GetProperty("matches")[0];

        var body = await GetAsync($"/api/admin/access/person?connectionId={profile}&id={match.GetProperty("id").GetString()}");

        var access = body.GetProperty("access");
        Assert.Equal("Mock User 10", access.GetProperty("name").GetString());
        var rows = access.GetProperty("projects").EnumerateArray()
            .Select(row => (row.GetProperty("project").GetString(), row.GetProperty("access").GetString(),
                string.Join(" > ", row.GetProperty("path").EnumerateArray().Select(step => step.GetString()))))
            .ToList();
        Assert.Contains(("Platform", "Project Administrator", ""), rows);
        Assert.Contains(("Platform", "Contributor", @"MOCK\Leads > MOCK\App-Devs"), rows);
        Assert.Contains(("Payments", "Contributor", @"MOCK\Leads > MOCK\App-Devs"), rows);
        Assert.DoesNotContain(rows, row => row.Item2 is null || row.Item1 == "DefaultCollection");
        // Project Valid Users holds everyone in the project, so it says nothing about access and is never listed.
        Assert.DoesNotContain(access.GetProperty("projects").EnumerateArray(), row => row.GetProperty("group").GetString() == "Project Valid Users");
        Assert.False(access.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Answers_are_kept_for_5_minutes_so_a_second_look_does_not_ask_azure_devops_again()
    {
        var profile = await ProfileAsync();
        await GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform");
        var before = _ado.Requests;

        await GetAsync($"/api/admin/access/project?connectionId={profile}&project=platform");

        Assert.Equal(before, _ado.Requests);
    }

    [Fact]
    public async Task A_failed_read_is_logged_with_the_step_the_kind_and_the_status_never_the_servers_words()
    {
        var profile = await ProfileAsync();
        _identityStatus = HttpStatusCode.InternalServerError;
        using var admin = Api.AdminClient();

        using var response = await admin.GetAsync($"/api/admin/access/person?connectionId={profile}&search=Mock", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        // The cause is kept for whoever runs the server (F-052 follow-up from the user's live session), while the
        // answer to the browser stays plain.
        var logged = Assert.Single(_logs.Messages, message => message.Contains("Access could not read Azure DevOps", StringComparison.Ordinal));
        Assert.Contains("searching people", logged, StringComparison.Ordinal);
        Assert.Contains("Unavailable", logged, StringComparison.Ordinal);
        Assert.Contains("500", logged, StringComparison.Ordinal);
        Assert.DoesNotContain("refused", logged, StringComparison.Ordinal);
        Assert.DoesNotContain(Pat, logged, StringComparison.Ordinal);
        Assert.DoesNotContain("refused", await TestApi.BodyAsync(response), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_account_not_allowed_to_read_identities_gets_a_plain_explanation()
    {
        var profile = await ProfileAsync();
        _identityStatus = HttpStatusCode.Forbidden;
        using var admin = Api.AdminClient();

        using var response = await admin.GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = JsonDocument.Parse(await TestApi.BodyAsync(response)).RootElement;
        Assert.Equal("urn:adopulse:problem:ado-not-permitted", problem.GetProperty("type").GetString());
        Assert.Contains("read identities", problem.GetProperty("detail").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unknown_project_is_404_and_a_missing_question_is_a_field_error()
    {
        var profile = await ProfileAsync();
        using var admin = Api.AdminClient();

        using var unknown = await admin.GetAsync($"/api/admin/access/project?connectionId={profile}&project=Nope", TestContext.Current.CancellationToken);
        using var noProject = await admin.GetAsync($"/api/admin/access/project?connectionId={profile}", TestContext.Current.CancellationToken);
        using var noSearch = await admin.GetAsync($"/api/admin/access/person?connectionId={profile}", TestContext.Current.CancellationToken);
        using var badId = await admin.GetAsync($"/api/admin/access/person?connectionId={profile}&id=not-a-guid", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noProject.StatusCode);
        Assert.Contains("\"project\"", await TestApi.BodyAsync(noProject), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, noSearch.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
        Assert.Contains("\"id\"", await TestApi.BodyAsync(badId), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_admins_may_ask_and_each_admin_has_a_small_window_of_requests()
    {
        var profile = await ProfileAsync();
        using var viewer = Api.Factory.CreateClientAs("victor", ConnectionApi.Viewers);
        using var anonymous = Api.Factory.CreateClient();
        using var admin = Api.AdminClient();

        using var refused = await viewer.GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform", TestContext.Current.CancellationToken);
        using var signedOut = await anonymous.GetAsync($"/api/admin/access/project?connectionId={profile}&project=Platform", TestContext.Current.CancellationToken);
        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var response = await admin.GetAsync($"/api/admin/access/person?connectionId={profile}&search=x{attempt}", TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }
}
