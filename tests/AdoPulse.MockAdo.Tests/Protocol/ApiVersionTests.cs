using System.Net;

namespace AdoPulse.MockAdo.Tests.Protocol;

[Trait("Category", "Integration")]
public sealed class ApiVersionTests(MockAdoFactory factory) : IClassFixture<MockAdoFactory>
{
    private const string Projects = "/DefaultCollection/_apis/projects";

    [Fact]
    public async Task Api_version_in_the_query_string_is_accepted()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync($"{Projects}?api-version=7.0", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Api_version_in_the_accept_header_is_accepted()
    {
        using var client = factory.CreateAuthenticatedClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Projects);
        request.Headers.TryAddWithoutValidation("Accept", "application/json; api-version=7.0");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Missing_api_version_returns_ado_400()
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(Projects, TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("6.0")]
    [InlineData("7.1")]
    [InlineData("7.0-preview.1")]
    [InlineData("seven")]
    [InlineData("")]
    public async Task Unsupported_api_version_returns_ado_400(string version)
    {
        using var client = factory.CreateAuthenticatedClient();

        using var response = await client.GetAsync(
            $"{Projects}?api-version={Uri.EscapeDataString(version)}", TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Unsupported_api_version_in_the_accept_header_returns_ado_400()
    {
        using var client = factory.CreateAuthenticatedClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, Projects);
        request.Headers.TryAddWithoutValidation("Accept", "application/json; api-version=5.1");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }
}
