using System.Net;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class RateLimitTests : IDisposable
{
    private readonly TestApi _api = new(new Dictionary<string, string?>
    {
        ["RateLimiting:PermitLimit"] = "3",
        ["RateLimiting:WindowSeconds"] = "60",
    });

    public void Dispose() => _api.Dispose();

    private static async Task<HttpStatusCode[]> RequestAsync(HttpClient client, int count, string path = "/api/me")
    {
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < count; i++)
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            statuses.Add(response.StatusCode);
        }
        return [.. statuses];
    }

    [Fact]
    public async Task Requests_beyond_the_limit_get_429_with_retry_after()
    {
        using var client = _api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers");
        await RequestAsync(client, 3);

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.NotNull(response.Headers.RetryAfter);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Each_user_has_their_own_limit()
    {
        using var alice = _api.Factory.CreateClientAs("alice", "CONTOSO\\AdoPulse-Viewers");
        using var bob = _api.Factory.CreateClientAs("bob", "CONTOSO\\AdoPulse-Viewers");
        await RequestAsync(alice, 4);

        var bobStatuses = await RequestAsync(bob, 3);

        Assert.All(bobStatuses, status => Assert.Equal(HttpStatusCode.OK, status));
    }

    [Fact]
    public async Task Anonymous_requests_are_limited_too()
    {
        using var client = _api.Factory.CreateClient();

        var statuses = await RequestAsync(client, 4);

        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[^1]);
    }

    [Fact]
    public async Task Health_probes_are_not_rate_limited()
    {
        using var client = _api.Factory.CreateClient();

        var statuses = await RequestAsync(client, 6, "/health/live");

        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
    }
}
