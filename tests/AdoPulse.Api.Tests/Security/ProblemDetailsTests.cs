using System.Net;
using System.Text.Json;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class ProblemDetailsTests : IDisposable
{
    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    [Fact]
    public async Task Unhandled_errors_are_problem_details_without_internals()
    {
        using var client = _api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers");

        using var response = await client.GetAsync(ApiFactory.ThrowPath, TestContext.Current.CancellationToken);
        var body = await TestApi.BodyAsync(response);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(500, JsonDocument.Parse(body).RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain("secret internal detail", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperationException", body, StringComparison.Ordinal);
        Assert.DoesNotContain("internal\\\\path", body, StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/no-such-page", true, HttpStatusCode.NotFound)]
    [InlineData("/api/me", false, HttpStatusCode.Unauthorized)]
    public async Task Status_code_errors_are_problem_details(string path, bool signedIn, HttpStatusCode status)
    {
        using var client = signedIn ? _api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers") : _api.Factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Forbidden_is_a_problem_too()
    {
        using var client = _api.Factory.CreateClientAs("mallory", "CONTOSO\\Domain Users");

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
