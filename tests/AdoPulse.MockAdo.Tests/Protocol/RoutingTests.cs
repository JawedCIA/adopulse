using System.Net;

namespace AdoPulse.MockAdo.Tests.Protocol;

[Trait("Category", "Integration")]
public sealed class RoutingTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    [Fact]
    public async Task Projects_returns_an_empty_list_envelope()
    {
        // Since F-012 the projects are real; filtering on a state no project has still gives the empty envelope.
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/DefaultCollection/_apis/projects?stateFilter=deleted&api-version=7.0", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"count":0,"value":[]}""", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(response.Headers.Contains("x-ms-continuationtoken"));
    }

    [Theory]
    [InlineData("defaultcollection")]
    [InlineData("DEFAULTCOLLECTION")]
    public async Task Collection_names_match_case_insensitively(string collection)
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            $"/{collection}/_apis/projects?api-version=7.0", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_collection_returns_ado_404()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/OtherCollection/_apis/projects?api-version=7.0", TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("/DefaultCollection/_apis/no-such-area?api-version=7.0")]
    [InlineData("/DefaultCollection/_apis/no-such-area")]
    [InlineData("/DefaultCollection/SomeProject/_apis/build/builds?api-version=7.0")]
    public async Task Unknown_api_route_returns_ado_404(string url)
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Project_scoped_route_in_unknown_collection_returns_ado_404()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            "/OtherCollection/SomeProject/_apis/build/builds?api-version=7.0", TestContext.Current.CancellationToken);

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Contains("OtherCollection", body.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_endpoint_is_anonymous()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/healthz", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
