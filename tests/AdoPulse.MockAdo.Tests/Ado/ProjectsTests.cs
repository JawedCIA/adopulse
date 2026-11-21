using System.Net;

namespace AdoPulse.MockAdo.Tests.Ado;

[Trait("Category", "Integration")]
public sealed class ProjectsTests : AdoApiTestBase
{
    [Fact]
    public async Task Returns_the_scenario_projects_as_team_project_references()
    {
        var projects = Values(await GetJsonAsync($"{Collection}/projects"));

        Assert.Equal(["Platform", "Payments", "Portal"], projects.Select(p => p.GetProperty("name").GetString()));
        var platform = projects[0];
        var id = Engine.Current.Collections[0].Projects[0].Id;
        Assert.Equal(id.ToString(), platform.GetProperty("id").GetString());
        Assert.Equal($"http://localhost/DefaultCollection/_apis/projects/{id}", platform.GetProperty("url").GetString());
        Assert.Equal("wellFormed", platform.GetProperty("state").GetString());
        Assert.Equal("private", platform.GetProperty("visibility").GetString());
        Assert.True(platform.GetProperty("revision").GetInt64() > 0);
        Assert.True(platform.TryGetProperty("lastUpdateTime", out _));
        Assert.False(platform.TryGetProperty("description", out _));
    }

    [Fact]
    public async Task Top_skip_and_continuation_token_page_through_projects()
    {
        using var first = await GetAsync($"{Collection}/projects?$top=2");
        var token = first.Headers.GetValues("x-ms-continuationtoken").Single();
        var second = Values(await GetJsonAsync($"{Collection}/projects?$top=2&continuationToken={Uri.EscapeDataString(token)}"));
        var skipped = Values(await GetJsonAsync($"{Collection}/projects?$skip=1"));

        Assert.Equal(["Portal"], second.Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(["Payments", "Portal"], skipped.Select(p => p.GetProperty("name").GetString()));
    }

    [Theory]
    [InlineData("wellFormed", 3)]
    [InlineData("all", 4)]
    [InlineData("createPending", 1)]
    [InlineData("WELLFORMED", 3)]
    [InlineData("deleted", 0)]
    [InlineData("new", 0)]
    // The default scenario has three wellFormed projects and one stuck in createPending (F-051).
    public async Task State_filter_selects_projects_by_state(string state, int expected)
    {
        var projects = Values(await GetJsonAsync($"{Collection}/projects?stateFilter={state}"));

        Assert.Equal(expected, projects.Length);
    }

    [Fact]
    public async Task Pending_projects_appear_only_through_their_state_filter_or_all()
    {
        LoadScenario(json => json["collections"]![0]!["pendingProjects"] = System.Text.Json.Nodes.JsonNode.Parse(
            "[{\"name\":\"Migration Sandbox\",\"state\":\"createPending\",\"hoursAgo\":3},{\"name\":\"Old Tools\",\"state\":\"deleting\",\"hoursAgo\":0.25}]"));

        var pending = Values(await GetJsonAsync($"{Collection}/projects?stateFilter=createPending"));
        var deleting = Values(await GetJsonAsync($"{Collection}/projects?stateFilter=deleting"));
        var all = Values(await GetJsonAsync($"{Collection}/projects?stateFilter=all"));
        var normal = Values(await GetJsonAsync($"{Collection}/projects"));

        var sandbox = Assert.Single(pending);
        Assert.Equal(("Migration Sandbox", "createPending"), (sandbox.GetProperty("name").GetString(), sandbox.GetProperty("state").GetString()));
        Assert.Equal(Engine.Current.Now.AddHours(-3), sandbox.GetProperty("lastUpdateTime").GetDateTimeOffset());
        Assert.Equal(["Old Tools"], deleting.Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(4, all.Length);
        Assert.Equal(["Platform", "Payments"], normal.Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(sandbox.GetProperty("id").GetString(), Values(await GetJsonAsync($"{Collection}/projects?stateFilter=createPending"))[0].GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("stateFilter=sideways")]
    [InlineData("$skip=-1")]
    [InlineData("$skip=x")]
    public async Task Invalid_parameters_return_ado_400(string query)
    {
        using var response = await GetAsync($"{Collection}/projects?{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unknown_project_in_a_project_route_returns_ado_404()
    {
        using var response = await GetAsync("/DefaultCollection/NoSuchProject/_apis/build/builds");

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("PlaceholderProjectNotFound", body.GetProperty("typeKey").GetString());
    }

    [Theory]
    [InlineData("Platform")]
    [InlineData("platform")]
    [InlineData("id")]
    public async Task Projects_resolve_by_name_or_id_in_project_routes(string project)
    {
        var key = project == "id" ? Engine.Current.Collections[0].Projects[0].Id.ToString() : project;

        using var response = await GetAsync($"/DefaultCollection/{key}/_apis/no-such-area");

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("PlaceholderApiRouteNotFound", body.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task Collections_come_from_the_loaded_scenario()
    {
        LoadScenario(s => s["collections"]![0]!["name"] = "SecondCollection");

        using var renamed = await GetAsync("/SecondCollection/_apis/projects");
        using var old = await GetAsync($"{Collection}/projects");

        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        await AdoErrorAssert.IsAdoErrorAsync(old, HttpStatusCode.NotFound);
    }
}
