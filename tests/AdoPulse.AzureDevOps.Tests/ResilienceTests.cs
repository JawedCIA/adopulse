using System.Net;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 4: retries with backoff and jitter, Retry-After, and the circuit breaker.</summary>
public sealed class ResilienceTests
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private readonly RecordedDelays _delays = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 15, 9, 0, 0, TimeSpan.Zero));

    private AdoClient Client(FakeAdo fake, CircuitBreaker? breaker = null, double jitter = 0.5) => AdoClient.Create(
        new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "example-pat" },
        time: _clock,
        breaker: breaker,
        transport: fake,
        hooks: new AdoClientHooks { Delay = _delays.Delay, Jitter = () => jitter });

    private static Task<IReadOnlyList<Dtos.AgentPool>> Pools(AdoClient client) =>
        client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_wiql_query_is_a_read_and_is_retried_like_a_get()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.ServiceUnavailable), () => FakeAdo.Json("{\"workItems\":[{\"id\":3}]}"));
        using var client = Client(fake);

        var ids = await client.QueryWiqlAsync("DefaultCollection", "Platform", "SELECT [System.Id] FROM WorkItems", 10, false, TestContext.Current.CancellationToken);

        Assert.Equal([3], ids);
        Assert.Equal(2, fake.Requests.Count);
        Assert.All(fake.Requests, request => Assert.Equal(HttpMethod.Post, request.Method));
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Transient_statuses_are_retried_until_one_succeeds(HttpStatusCode status)
    {
        var fake = new FakeAdo(() => FakeAdo.Status(status), () => FakeAdo.Status(status), () => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = Client(fake);

        var pools = await Pools(client);

        Assert.Empty(pools);
        Assert.Equal(3, fake.Requests.Count);
    }

    [Fact]
    public async Task Network_errors_are_retried()
    {
        var fake = new FakeAdo((_, attempt) => attempt == 0
            ? throw new HttpRequestException("connection reset")
            : Task.FromResult(FakeAdo.Json("{\"count\":0,\"value\":[]}")));
        using var client = Client(fake);

        await Pools(client);

        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task After_three_attempts_the_last_failure_is_reported()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.ServiceUnavailable));
        using var client = Client(fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => Pools(client));

        Assert.Equal(AdoErrorKind.Unavailable, error.Kind);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Equal(3, fake.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, AdoErrorKind.InvalidResponse)]
    [InlineData(HttpStatusCode.Unauthorized, AdoErrorKind.AuthFailed)]
    [InlineData(HttpStatusCode.Forbidden, AdoErrorKind.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, AdoErrorKind.NotFound)]
    public async Task Client_errors_are_never_retried(HttpStatusCode status, AdoErrorKind kind)
    {
        var fake = new FakeAdo(() => FakeAdo.Status(status));
        using var client = Client(fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => Pools(client));

        Assert.Equal(kind, error.Kind);
        Assert.Single(fake.Requests);
        Assert.Empty(_delays.Waits);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    public async Task Backoff_doubles_with_jitter_inside_its_bounds(double jitter)
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.ServiceUnavailable));
        using var client = Client(fake, jitter: jitter);

        await Assert.ThrowsAsync<AdoException>(() => Pools(client));

        // Base delay 1 s, doubling; jitter scales each wait between 50% and 100% of it.
        var factor = 0.5 + (jitter * 0.5);
        Assert.Equal([TimeSpan.FromSeconds(1 * factor), TimeSpan.FromSeconds(2 * factor)], _delays.Waits);
    }

    [Fact]
    public async Task Retry_after_is_honored()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(42)), () => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = Client(fake);

        await Pools(client);

        Assert.Equal([TimeSpan.FromSeconds(42)], _delays.Waits);
    }

    [Fact]
    public async Task A_retry_after_longer_than_60_seconds_fails_at_once_as_rate_limited()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromSeconds(61)));
        using var client = Client(fake);

        var error = await Assert.ThrowsAsync<AdoException>(() => Pools(client));

        Assert.Equal(AdoErrorKind.RateLimited, error.Kind);
        Assert.Equal(TimeSpan.FromSeconds(61), error.RetryAfter);
        Assert.Single(fake.Requests);
        Assert.Empty(_delays.Waits);
    }

    [Fact]
    public async Task The_circuit_opens_after_five_failed_requests_and_fails_fast()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.ServiceUnavailable));
        var breaker = new CircuitBreaker(_clock, threshold: 5, openFor: TimeSpan.FromSeconds(30));
        using var client = Client(fake, breaker);
        for (var request = 0; request < 5; request++)
        {
            await Assert.ThrowsAsync<AdoException>(() => Pools(client));
        }
        var sent = fake.Requests.Count;

        var error = await Assert.ThrowsAsync<AdoException>(() => Pools(client));

        Assert.Equal(AdoErrorKind.Unavailable, error.Kind);
        Assert.Contains("paused", error.Message, StringComparison.Ordinal);
        Assert.Equal(sent, fake.Requests.Count);
    }

    [Fact]
    public async Task The_circuit_lets_a_request_through_after_30_seconds_and_closes_on_success()
    {
        var healthy = false;
        var fake = new FakeAdo((_, _) => Task.FromResult(healthy ? FakeAdo.Json("{\"count\":0,\"value\":[]}") : FakeAdo.Status(HttpStatusCode.ServiceUnavailable)));
        var breaker = new CircuitBreaker(_clock, threshold: 5, openFor: TimeSpan.FromSeconds(30));
        using var client = Client(fake, breaker);
        for (var request = 0; request < 5; request++)
        {
            await Assert.ThrowsAsync<AdoException>(() => Pools(client));
        }

        _clock.Advance(TimeSpan.FromSeconds(29));
        await Assert.ThrowsAsync<AdoException>(() => Pools(client));
        _clock.Advance(TimeSpan.FromSeconds(1));
        healthy = true;
        await Pools(client);
        healthy = false;

        // Closed again: one failure does not open it.
        await Assert.ThrowsAsync<AdoException>(() => Pools(client));
        healthy = true;
        await Pools(client);
    }

    [Fact]
    public async Task Answers_like_401_and_404_do_not_count_toward_the_circuit()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.NotFound));
        var breaker = new CircuitBreaker(_clock, threshold: 5, openFor: TimeSpan.FromSeconds(30));
        using var client = Client(fake, breaker);

        for (var request = 0; request < 7; request++)
        {
            var error = await Assert.ThrowsAsync<AdoException>(() => Pools(client));
            Assert.Equal(AdoErrorKind.NotFound, error.Kind);
        }

        Assert.Equal(7, fake.Requests.Count);
    }
}
