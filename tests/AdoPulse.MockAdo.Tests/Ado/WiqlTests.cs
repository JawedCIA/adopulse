using System.Globalization;
using System.Net;
using System.Text;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

[Trait("Category", "Integration")]
public sealed class WiqlTests : WorkItemApiTestBase
{
    [Fact]
    public async Task Wiql_returns_references_to_the_matching_work_items()
    {
        var expected = Store.Items
            .Where(item => item is { ProjectName: "Platform", Type: "Bug" } && item.State != "Closed")
            .Select(item => item.Id).OrderDescending().ToArray();

        var result = await WiqlJsonAsync("""
            SELECT [System.Id], [System.State] FROM WorkItems
            WHERE [System.TeamProject] = @project AND [System.WorkItemType] = 'Bug' AND [System.State] <> 'Closed'
            ORDER BY [System.Id] DESC
            """);

        Assert.NotEmpty(expected);
        Assert.Equal(expected, result.GetProperty("workItems").EnumerateArray().Select(item => item.GetProperty("id").GetInt32()));
        Assert.Equal("flat", result.GetProperty("queryType").GetString());
        Assert.Equal("workItem", result.GetProperty("queryResultType").GetString());
        Assert.Equal(Engine.Current.Now, Date(result.GetProperty("asOf")));
        Assert.Equal(["System.Id:ID", "System.State:State"], result.GetProperty("columns").EnumerateArray()
            .Select(column => $"{column.GetProperty("referenceName").GetString()}:{column.GetProperty("name").GetString()}"));
        Assert.Equal("http://localhost/DefaultCollection/_apis/wit/fields/System.State",
            result.GetProperty("columns")[1].GetProperty("url").GetString());
        var sort = Assert.Single(result.GetProperty("sortColumns").EnumerateArray());
        Assert.True(sort.GetProperty("descending").GetBoolean());
        Assert.Equal("System.Id", sort.GetProperty("field").GetProperty("referenceName").GetString());
        var first = result.GetProperty("workItems")[0];
        Assert.Equal($"http://localhost/DefaultCollection/_apis/wit/workItems/{expected[0]}", first.GetProperty("url").GetString());
        Assert.False(result.TryGetProperty("workItemRelations", out _));
    }

    [Fact]
    public async Task Counts_by_type_and_state_through_wiql_and_batched_reads_match_the_simulation()
    {
        var ids = await WiqlIdsAsync("SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var batch in ids.Chunk(200))
        {
            var values = Values(await GetJsonAsync(
                $"{Collection}/wit/workitems?ids={string.Join(',', batch)}&fields=System.Id,System.TeamProject,System.WorkItemType,System.State,System.ChangedDate"));
            Assert.Equal(batch.Length, values.Length);
            foreach (var fields in values.Select(value => value.GetProperty("fields")))
            {
                Assert.Equal("Platform", fields.GetProperty("System.TeamProject").GetString());
                var key = $"{fields.GetProperty("System.WorkItemType").GetString()}/{fields.GetProperty("System.State").GetString()}";
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        var expected = Store.Items.Where(item => item.ProjectName == "Platform")
            .GroupBy(item => $"{item.Type}/{item.State}")
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        Assert.True(ids.Length > 1000, $"Platform has only {ids.Length} work items.");
        Assert.Equal(expected.OrderBy(pair => pair.Key, StringComparer.Ordinal), counts.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Project_routes_take_a_name_or_id_and_the_macro_follows_the_route()
    {
        var payments = Engine.Current.Collections[0].Projects.Single(project => project.Name == "Payments");
        const string Query = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project";

        var byId = await WiqlIdsAsync(Query, $"/DefaultCollection/{payments.Id}/_apis/wit/wiql");
        var byName = await WiqlIdsAsync(Query, "/defaultcollection/PAYMENTS/_apis/wit/wiql");

        Assert.Equal(Store.Items.Where(item => item.ProjectName == "Payments").Select(item => item.Id), byId);
        Assert.Equal(byId, byName);
    }

    [Fact]
    public async Task Collection_scope_queries_every_project_but_has_no_project_macro()
    {
        var all = await WiqlIdsAsync("SELECT [System.Id] FROM WorkItems WHERE [System.WorkItemType] = 'Epic'", "/DefaultCollection/_apis/wit/wiql");
        using var response = await PostWiqlAsync("SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project", "/DefaultCollection/_apis/wit/wiql");

        Assert.Equal(Store.Items.Where(item => item.Type == "Epic").Select(item => item.Id), all);
        Assert.Equal(3, Store.Items.Where(item => all.Contains(item.Id)).Select(item => item.ProjectName).Distinct().Count());
        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderWiqlNotSupported", error.GetProperty("typeKey").GetString());
    }

    [Theory]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.State] = 'Active' OR [System.State] = 'New'", "OR")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [State] = 'Active'", "'State'")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.AssignedTo] = @me", "System.AssignedTo")]
    [InlineData("SELECT [System.Id] FROM WorkItemLinks", "WorkItemLinks")]
    [InlineData("SELECT [System.Id] FROM WorkItems WHERE [System.ChangedDate] > '2026-01-01T10:00:00Z'", "timePrecision")]
    [InlineData("", "empty")]
    public async Task Queries_outside_the_subset_return_an_ado_400_that_says_why(string query, string reason)
    {
        using var response = await PostWiqlAsync(query);

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderWiqlNotSupported", error.GetProperty("typeKey").GetString());
        Assert.Contains(reason, error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_query_over_32000_characters_is_rejected()
    {
        var query = "SELECT [System.Id] FROM WorkItems WHERE [System.State] IN ("
            + string.Join(", ", Enumerable.Repeat("'Active'", 4000)) + ")";

        using var response = await PostWiqlAsync(query);

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Contains("32000", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"query\": 5}")]
    [InlineData("")]
    public async Task Malformed_bodies_return_an_ado_400(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await PostAsync($"{ProjectWiql}?api-version=7.0", content);

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderInvalidParameter", error.GetProperty("typeKey").GetString());
        Assert.Contains("query", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_oversized_body_returns_an_ado_400()
    {
        using var content = new StringContent($"{{\"query\": \"{new string(' ', 300_000)}\"}}", Encoding.UTF8, "application/json");

        using var response = await PostAsync($"{ProjectWiql}?api-version=7.0", content);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("&$top=0")]
    [InlineData("&$top=abc")]
    [InlineData("&timePrecision=maybe")]
    public async Task Invalid_parameters_return_an_ado_400(string parameters)
    {
        using var response = await PostWiqlAsync("SELECT [System.Id] FROM WorkItems", parameters: parameters);

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderInvalidParameter", error.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task Requests_need_a_pat_and_an_api_version()
    {
        using var anonymous = Factory.CreateClient();
        using var body = new StringContent("{\"query\": \"SELECT [System.Id] FROM WorkItems\"}", Encoding.UTF8, "application/json");
        using var sameBody = new StringContent("{\"query\": \"SELECT [System.Id] FROM WorkItems\"}", Encoding.UTF8, "application/json");
        using var unauthorized = await anonymous.PostAsync($"{ProjectWiql}?api-version=7.0", body, TestContext.Current.CancellationToken);
        using var noVersion = await PostAsync(ProjectWiql, sameBody);

        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        var error = await AdoErrorAssert.IsAdoErrorAsync(noVersion, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderApiVersionMissing", error.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task Top_caps_the_results()
    {
        var ids = await WiqlIdsAsync("SELECT [System.Id] FROM WorkItems ORDER BY [System.CreatedDate] DESC", parameters: "&$top=5");

        Assert.Equal(Store.Items.OrderByDescending(item => item.CreatedDate).Take(5).Select(item => item.Id), ids);
    }

    [Fact]
    public async Task Changed_date_queries_find_what_the_running_simulation_changed()
    {
        var start = Engine.Current.Now;
        Engine.Advance(TimeSpan.FromHours(2));

        var ids = await WiqlIdsAsync(
            $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.ChangedDate] > '{Iso(start)}'",
            parameters: "&timePrecision=true");
        var today = await WiqlIdsAsync("SELECT [System.Id] FROM WorkItems WHERE [System.ChangedDate] >= @today - 1 AND [System.TeamProject] = @project");

        var expected = Store.Items.Where(item => item.ProjectName == "Platform" && item.ChangedDate > start).Select(item => item.Id).ToArray();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, ids);
        Assert.Superset(expected.ToHashSet(), today.ToHashSet());
    }

    [Fact]
    public async Task Over_20000_results_return_the_ado_error_and_created_date_ranges_split_the_query()
    {
        Engine.Load(ScenarioCatalog.Load("large"));
        var platform = Store.Items.Count(item => item.ProjectName == "Platform");
        var middle = Engine.Current.Now.UtcDateTime.Date.AddDays(-365).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        const string Whole = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project";

        using var tooMany = await PostWiqlAsync(Whole);
        var older = await WiqlIdsAsync($"{Whole} AND [System.CreatedDate] < '{middle}'");
        var newer = await WiqlIdsAsync($"{Whole} AND [System.CreatedDate] >= '{middle}'");
        var top = await WiqlIdsAsync(Whole, parameters: "&$top=20000");

        Assert.True(platform > 20_000, $"Platform has only {platform} work items.");
        var error = await AdoErrorAssert.IsAdoErrorAsync(tooMany, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderWiqlTooManyResults", error.GetProperty("typeKey").GetString());
        Assert.Contains(platform.ToString(CultureInfo.InvariantCulture), error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.InRange(older.Length, 1, 20_000);
        Assert.InRange(newer.Length, 1, 20_000);
        Assert.Equal(platform, older.Length + newer.Length);
        Assert.Empty(older.Intersect(newer));
        Assert.Equal(20_000, top.Length);
    }

    [Fact]
    public async Task Exactly_20000_results_are_allowed()
    {
        Engine.Load(ScenarioCatalog.Load("large"));
        var twentyThousandth = Store.Items.Where(item => item.ProjectName == "Platform").ElementAt(19_999).Id;

        var ids = await WiqlIdsAsync($"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Id] <= {twentyThousandth}");

        Assert.Equal(20_000, ids.Length);
    }
}
