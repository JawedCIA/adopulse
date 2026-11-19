using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-044 criteria 1 and 2: work item counts from Analytics OData, and the probe's analytics area.</summary>
public sealed class AnalyticsClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static (AdoClient Client, FakeAdo Fake) Fake(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var fake = new FakeAdo((request, _) => Task.FromResult(respond(request)));
        var client = AdoClient.Create(
            new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" },
            transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });
        return (client, fake);
    }

    private static HttpResponseMessage Page(string rows, string? next = null) => FakeAdo.Json(
        $"{{\"@odata.context\":\"x\",\"value\":[{rows}]{(next is null ? "" : $",\"@odata.nextLink\":\"{next}\"")}}}");

    [Fact]
    public async Task Counts_by_type_and_state_come_from_the_mocks_analytics()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = (await client.GetProjectsAsync(MockAdoServer.Collection, 10, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;

        var counts = await client.CountWorkItemsByTypeAndStateAsync(MockAdoServer.Collection, project, TestContext.Current.CancellationToken);
        var ids = await client.QueryWiqlAsync(MockAdoServer.Collection, project,
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project", 20_000, false, TestContext.Current.CancellationToken);

        Assert.NotEmpty(counts);
        Assert.All(counts, row => Assert.True(row.Count > 0 && !string.IsNullOrEmpty(row.WorkItemType) && !string.IsNullOrEmpty(row.State)));
        Assert.Equal(ids.Count, counts.Sum(row => row.Count));
    }

    [Fact]
    public async Task The_query_is_the_documented_aggregation_on_the_project_scoped_v2_endpoint_without_an_api_version()
    {
        var (client, fake) = Fake(_ => Page("{\"WorkItemType\":\"Bug\",\"State\":\"New\",\"Count\":3}"));
        using (client)
        {
            var counts = await client.CountWorkItemsByTypeAndStateAsync("Default Collection", "Pay ments", TestContext.Current.CancellationToken);

            Assert.Equal([("Bug", "New", 3)], counts.Select(row => (row.WorkItemType, row.State, row.Count)));
        }
        var request = Assert.Single(fake.Requests);
        Assert.Equal("/tfs/Default%20Collection/Pay%20ments/_odata/v2.0/WorkItems", request.RequestUri!.AbsolutePath);
        Assert.Equal("?$apply=groupby((WorkItemType,%20State),%20aggregate($count%20as%20Count))", request.RequestUri.Query);
        Assert.DoesNotContain("api-version", request.RequestUri.Query, StringComparison.Ordinal);
        Assert.Contains("odata.metadata=minimal", request.Headers.Accept.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_next_link_under_the_base_url_is_followed()
    {
        var (client, fake) = Fake(request => request.RequestUri!.Query.Contains("skiptoken", StringComparison.Ordinal)
            ? Page("{\"WorkItemType\":\"Bug\",\"State\":\"Closed\",\"Count\":2}")
            : Page("{\"WorkItemType\":\"Bug\",\"State\":\"New\",\"Count\":3}", "https://ado.example.local/tfs/DefaultCollection/Platform/_odata/v2.0/WorkItems?$skiptoken=12345"));
        using (client)
        {
            var counts = await client.CountWorkItemsByTypeAndStateAsync("DefaultCollection", "Platform", TestContext.Current.CancellationToken);

            Assert.Equal([("New", 3), ("Closed", 2)], counts.Select(row => (row.State, row.Count)));
        }
        Assert.Equal(2, fake.Requests.Count);
    }

    [Theory]
    [InlineData("https://elsewhere.example.local/tfs/DefaultCollection/Platform/_odata/v2.0/WorkItems?$skiptoken=1")]
    [InlineData("http://ado.example.local/tfs/DefaultCollection/Platform/_odata/v2.0/WorkItems?$skiptoken=1")]
    [InlineData("https://ado.example.local/other/_odata/v2.0/WorkItems?$skiptoken=1")]
    [InlineData("/tfs/DefaultCollection/Platform/_odata/v2.0/WorkItems?$skiptoken=1")]
    public async Task A_next_link_outside_the_base_url_is_refused(string next)
    {
        var (client, fake) = Fake(_ => Page("{\"WorkItemType\":\"Bug\",\"State\":\"New\",\"Count\":3}", next));
        using (client)
        {
            var error = await Assert.ThrowsAsync<AdoException>(() =>
                client.CountWorkItemsByTypeAndStateAsync("DefaultCollection", "Platform", TestContext.Current.CancellationToken));

            Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
            Assert.Contains("next page", error.Message, StringComparison.Ordinal);
        }
        Assert.Single(fake.Requests);
    }

    [Fact]
    public async Task An_odata_error_body_becomes_the_message_kept_short()
    {
        var long_ = new string('x', 2000);
        var (client, _) = Fake(_ => FakeAdo.Json($"{{\"error\":{{\"code\":\"0\",\"message\":\"VS403670: too many columns {long_}\"}}}}", HttpStatusCode.BadRequest));
        using (client)
        {
            var error = await Assert.ThrowsAsync<AdoException>(() =>
                client.CountWorkItemsByTypeAndStateAsync("DefaultCollection", "Platform", TestContext.Current.CancellationToken));

            Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
            Assert.StartsWith("Analytics refused the query (400): VS403670: too many columns", error.Message, StringComparison.Ordinal);
            Assert.True(error.Message.Length <= 400);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone, AdoErrorKind.NotFound)]
    [InlineData(HttpStatusCode.NotFound, AdoErrorKind.NotFound)]
    [InlineData(HttpStatusCode.Forbidden, AdoErrorKind.Forbidden)]
    public async Task Missing_or_refused_analytics_is_reported_by_kind(HttpStatusCode status, AdoErrorKind kind)
    {
        var (client, _) = Fake(_ => FakeAdo.Status(status));
        using (client)
        {
            var error = await Assert.ThrowsAsync<AdoException>(() =>
                client.CountWorkItemsByTypeAndStateAsync("DefaultCollection", "Platform", TestContext.Current.CancellationToken));

            Assert.Equal(kind, error.Kind);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "notPermitted")]
    [InlineData(HttpStatusCode.NotFound, "notAvailable")]
    [InlineData(HttpStatusCode.Gone, "notAvailable")]
    [InlineData(HttpStatusCode.BadRequest, "notAvailable")]
    public async Task The_probe_checks_analytics_through_the_first_projects_total(HttpStatusCode status, string expected)
    {
        var paths = new List<string>();
        var (client, _) = Fake(request =>
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return request.RequestUri.AbsolutePath.Contains("/_odata/", StringComparison.Ordinal) ? FakeAdo.Status(status) : FakeAdo.Projects(2);
        });
        using (client)
        {
            var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

            Assert.True(report.Succeeded);
            Assert.Equal(expected, report.Areas.Single(area => area.Area == "analytics").Status);
        }
        Assert.Contains("/tfs/DefaultCollection/p0/_odata/v2.0/WorkItems?$apply=aggregate($count%20as%20Count)", paths);
    }
}
