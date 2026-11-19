using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-044: the Analytics OData WorkItems entity set, project-scoped, with only the documented aggregations
/// (Microsoft Learn: Aggregate work tracking data using Analytics; OData query guidelines; OData API versioning).
/// </summary>
[Trait("Category", "Integration")]
public sealed class AnalyticsTests : WorkItemApiTestBase
{
    private const string ByTypeAndState = "$apply=groupby((WorkItemType, State), aggregate($count as Count))";
    private const string Total = "$apply=aggregate($count as Count)";

    private static string Url(string apply, string version = "v2.0", string project = "Platform") =>
        $"/DefaultCollection/{project}/_odata/{version}/WorkItems?{apply}";

    /// <summary>OData URLs carry their version in the path: no api-version, unlike the REST helper.</summary>
    private new async Task<HttpResponseMessage> GetAsync(string url)
    {
        using var client = Factory.CreateAuthenticatedClient();
        return await client.GetAsync(url, TestContext.Current.CancellationToken);
    }

    private async Task<JsonElement> ODataAsync(string url)
    {
        using var response = await GetAsync(url);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Counts_by_type_and_state_match_the_projects_work_items()
    {
        var body = await ODataAsync(Url(ByTypeAndState));

        var rows = body.GetProperty("value").EnumerateArray()
            .Select(row => (row.GetProperty("WorkItemType").GetString()!, row.GetProperty("State").GetString()!, row.GetProperty("Count").GetInt32()))
            .ToList();
        var expected = Store.Items.Where(item => item.ProjectName == "Platform")
            .GroupBy(item => (item.Type, item.State))
            .Select(group => (group.Key.Type, group.Key.State, group.Count()))
            .OrderBy(row => row.Type, StringComparer.Ordinal).ThenBy(row => row.State, StringComparer.Ordinal)
            .ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, rows.OrderBy(row => row.Item1, StringComparer.Ordinal).ThenBy(row => row.Item2, StringComparer.Ordinal));
        Assert.EndsWith("/DefaultCollection/Platform/_odata/v2.0/$metadata#WorkItems", body.GetProperty("@odata.context").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_total_matches_what_wiql_returns_for_the_project()
    {
        var body = await ODataAsync(Url(Total));
        var ids = await WiqlIdsAsync("SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project");

        Assert.Equal(ids.Length, Assert.Single(body.GetProperty("value").EnumerateArray()).GetProperty("Count").GetInt32());
    }

    [Theory]
    [InlineData("v1.0")]
    [InlineData("v3.0-preview")]
    [InlineData("v4.0-preview")]
    public async Task Every_version_Server_2022_supports_is_served(string version)
    {
        var body = await ODataAsync(Url(Total, version));

        Assert.True(Assert.Single(body.GetProperty("value").EnumerateArray()).GetProperty("Count").GetInt32() > 0);
    }

    [Fact]
    public async Task An_unsupported_version_is_410_with_microsofts_message()
    {
        using var response = await GetAsync(Url(Total, "v5.0"));
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
        Assert.Contains("The v5.0 OData endpoint for Analytics is not supported.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$apply=groupby((AssignedTo), aggregate($count as Count))")]
    [InlineData("$apply=aggregate(StoryPoints with sum as Total)")]
    [InlineData("$filter=State eq 'Active'")]
    [InlineData("$apply=aggregate($count as Count)&$filter=State eq 'Active'")]
    [InlineData("$apply=aggregate($count as Count)&$select=State")]
    [InlineData("")]
    public async Task Anything_but_the_documented_aggregations_is_a_400_odata_error(string query)
    {
        using var response = await GetAsync($"/DefaultCollection/Platform/_odata/v2.0/WorkItems?{query}");
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = JsonDocument.Parse(text).RootElement.GetProperty("error");
        Assert.Equal("0", error.GetProperty("code").GetString());
        Assert.False(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
    }

    [Fact]
    public async Task A_collection_with_analytics_turned_off_answers_404()
    {
        LoadScenario(json => json["collections"]![0]!["analytics"] = false);

        using var response = await GetAsync(Url(Total));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_project_is_404_and_requests_need_credentials()
    {
        using var unknown = await GetAsync(Url(Total, project: "Nope"));
        using var anonymous = await Factory.CreateClient().GetAsync(Url(Total), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [Fact]
    public async Task Rows_match_the_documented_shapes()
    {
        var checker = new ContractChecker();
        var grouped = (await ODataAsync(Url(ByTypeAndState))).GetProperty("value").EnumerateArray().ToList();
        var total = (await ODataAsync(Url(Total))).GetProperty("value").EnumerateArray().ToList();

        Assert.Empty(grouped.SelectMany(row => checker.Check(row, "AnalyticsWorkItemTypeStateCount")));
        Assert.Empty(total.SelectMany(row => checker.Check(row, "AnalyticsWorkItemCount")));
        Assert.All(grouped, row => Assert.Equal(3, row.EnumerateObject().Count()));
    }

    [Fact]
    public void The_analytics_setting_defaults_to_on_and_must_be_true_or_false()
    {
        LoadScenario();
        Assert.True(Engine.Current.Collections[0].Settings.Analytics);

        var error = Assert.ThrowsAny<Exception>(() => LoadScenario(json => json["collections"]![0]!["analytics"] = JsonValue.Create("yes")));
        Assert.Contains("analytics", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
