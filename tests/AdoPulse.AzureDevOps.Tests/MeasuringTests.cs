using System.Net;
using AdoPulse.AzureDevOps.Http;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-051 criterion 1: every request is measured: its area, outcome, and duration, once however often it was retried.</summary>
public sealed class MeasuringTests
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private sealed class Recorder : IRequestObserver
    {
        public List<RequestObservation> Seen { get; } = [];

        public void Observe(RequestObservation observation)
        {
            lock (Seen)
            {
                Seen.Add(observation);
            }
        }
    }

    private readonly Recorder _recorder = new();
    private readonly RecordedDelays _delays = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero));

    private AdoClient Client(FakeAdo fake, AdoClientOptions? options = null, CircuitBreaker? breaker = null) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, options, _clock, breaker, fake,
            new AdoClientHooks { Delay = _delays.Delay }, _recorder);

    [Fact]
    public async Task A_successful_read_is_measured_with_its_area_and_how_long_it_took()
    {
        var fake = new FakeAdo((_, _) =>
        {
            _clock.Advance(TimeSpan.FromMilliseconds(340));
            return Task.FromResult(FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        });
        using var client = Client(fake);

        await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken);

        Assert.Equal(new RequestObservation("distributedtask", RequestOutcome.Success, TimeSpan.FromMilliseconds(340)), Assert.Single(_recorder.Seen));
    }

    [Fact]
    public async Task A_request_retried_until_it_worked_is_one_success_timed_from_first_send_to_last_answer()
    {
        var fake = new FakeAdo((_, attempt) =>
        {
            _clock.Advance(TimeSpan.FromMilliseconds(100));
            return Task.FromResult(attempt == 0 ? FakeAdo.Status(HttpStatusCode.ServiceUnavailable) : FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        });
        using var client = Client(fake);

        await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken);

        Assert.Equal(2, fake.Requests.Count);
        Assert.Equal(new RequestObservation("distributedtask", RequestOutcome.Success, TimeSpan.FromMilliseconds(200)), Assert.Single(_recorder.Seen));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, RequestOutcome.ClientError)]
    [InlineData(HttpStatusCode.Unauthorized, RequestOutcome.ClientError)]
    [InlineData(HttpStatusCode.TooManyRequests, RequestOutcome.Throttled)]
    [InlineData(HttpStatusCode.InternalServerError, RequestOutcome.ServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable, RequestOutcome.ServerError)]
    public async Task A_failed_answer_is_measured_by_what_went_wrong(HttpStatusCode status, RequestOutcome outcome)
    {
        var fake = new FakeAdo(() => FakeAdo.Status(status));
        using var client = Client(fake);

        await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(outcome, Assert.Single(_recorder.Seen).Outcome);
    }

    [Fact]
    public async Task A_wait_longer_than_allowed_is_throttled()
    {
        var fake = new FakeAdo(() => FakeAdo.Status(HttpStatusCode.TooManyRequests, TimeSpan.FromMinutes(10)));
        using var client = Client(fake);

        await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(RequestOutcome.Throttled, Assert.Single(_recorder.Seen).Outcome);
    }

    [Fact]
    public async Task No_answer_in_time_is_a_timeout()
    {
        var fake = new FakeAdo(async (_, _, aborted) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), aborted);
            return FakeAdo.Json("{}");
        });
        using var client = Client(fake, new AdoClientOptions { Timeout = TimeSpan.FromMilliseconds(50) });

        await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(RequestOutcome.Timeout, Assert.Single(_recorder.Seen).Outcome);
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_is_a_network_error()
    {
        var fake = new FakeAdo((_, _) => throw new HttpRequestException("connection refused"));
        using var client = Client(fake);

        await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(RequestOutcome.NetworkError, Assert.Single(_recorder.Seen).Outcome);
    }

    [Fact]
    public async Task A_request_the_open_circuit_refuses_is_measured_without_being_sent()
    {
        var breaker = new CircuitBreaker(_clock, threshold: 1);
        breaker.RecordFailure();
        var fake = new FakeAdo(() => FakeAdo.Json("{}"));
        using var client = Client(fake, breaker: breaker);

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.True(error.CircuitOpen);
        Assert.Equal(RequestOutcome.CircuitOpen, MeasuringHandler.OutcomeOf(error));
        Assert.Empty(fake.Requests);
        Assert.Equal(new RequestObservation("distributedtask", RequestOutcome.CircuitOpen, TimeSpan.Zero), Assert.Single(_recorder.Seen));
    }

    [Theory]
    [InlineData("tfs/DefaultCollection/_apis/projects", "core")]
    [InlineData("tfs/DefaultCollection/_apis/projects/abc/properties", "core")]
    [InlineData("tfs/DefaultCollection/_apis/distributedtask/pools/1/agents", "distributedtask")]
    [InlineData("tfs/DefaultCollection/Platform/_apis/build/builds", "build")]
    [InlineData("tfs/DefaultCollection/Platform/_apis/wit/wiql", "wit")]
    [InlineData("tfs/DefaultCollection/_apis/wit/workitems", "wit")]
    [InlineData("tfs/DefaultCollection/Platform/_apis/test/runs", "test")]
    [InlineData("tfs/DefaultCollection/Platform/_apis/git/repositories", "git")]
    [InlineData("tfs/DefaultCollection/Platform/_odata/v4.0-preview/WorkItems", "analytics")]
    [InlineData("tfs/DefaultCollection/_apis/connectionData", "other")]
    [InlineData("tfs/DefaultCollection/_apis/Build/Builds", "build")]
    public void The_area_comes_from_the_path_alone(string path, string area)
    {
        Assert.Equal(area, MeasuringHandler.AreaOf(new Uri(_base, "/" + path)));
    }
}
