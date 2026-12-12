using System.Net;
using AdoPulse.Api.Connections;
using AdoPulse.AzureDevOps;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Connections;

/// <summary>
/// F-075: a connection created from Connections:Seed runs its capability check (as Test connection does) once by
/// itself, so pages that need it fill in without a click, as in the Docker demo.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SeededConnectionCheckTests
{
    private static Dictionary<string, string?> Seed() => new()
    {
        ["Connections:Seed:0:Name"] = "Seeded",
        ["Connections:Seed:0:Kind"] = "Server",
        ["Connections:Seed:0:BaseUrl"] = "https://seeded.example.local",
        ["Connections:Seed:0:Collections:0"] = "DefaultCollection",
        ["Connections:Seed:0:ApiVersion"] = "7.0",
        ["Connections:Seed:0:AuthMode"] = "Pat",
        ["Connections:Seed:0:Secret"] = "seeded-pat-from-environment",
        ["Database:MigrateOnStartup"] = "true",
    };

    /// <summary>Answers every request to the seeded server with the given status, counting them.</summary>
    private sealed class FakeServer(HttpStatusCode status) : IAdoTransportProvider
    {
        public int Requests;

        public HttpMessageHandler? Create(AdoConnection connection) => new Answer(this);

        private sealed class Answer(FakeServer owner) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref owner.Requests);
                return Task.FromResult(new HttpResponseMessage(owner.Status) { Content = new StringContent("{}") });
            }
        }

        public HttpStatusCode Status { get; set; } = status;
    }

    private static Action<IServiceCollection> Using(FakeServer server, TimeSpan? retryDelay = null) => services =>
    {
        services.AddSingleton<IAdoTransportProvider>(server);
        services.AddSingleton(new SeededConnectionCheck.Settings { RetryDelay = retryDelay ?? TimeSpan.FromMilliseconds(10) });
    };

    private static async Task<ConnectionProfile> CheckedAsync(ApiFactory api)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var profile = await scope.ServiceProvider.GetRequiredService<AdoPulseDbContext>().ConnectionProfiles
                .AsNoTracking().SingleAsync(TestContext.Current.CancellationToken);
            if (profile.ProbedAt is not null)
            {
                return profile;
            }
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("The seeded connection was never checked.");
    }

    [Fact]
    public async Task A_new_seeded_connection_is_checked_by_itself_and_the_result_saved()
    {
        using var database = new TestDatabaseFile();
        var server = new FakeServer(HttpStatusCode.Forbidden);
        using var api = new ApiFactory(database, Seed(), testSignIn: true, testServices: Using(server));
        _ = api.Services;

        var profile = await CheckedAsync(api);

        Assert.True(server.Requests > 0);
        Assert.False(string.IsNullOrWhiteSpace(profile.ProbeSummary));
    }

    [Fact]
    public async Task A_check_that_learns_nothing_is_tried_again_a_few_times_then_left()
    {
        using var database = new TestDatabaseFile();
        var server = new FakeServer(HttpStatusCode.Unauthorized);
        using var api = new ApiFactory(database, Seed(), testSignIn: true, testServices: Using(server));
        _ = api.Services;
        var check = api.Services.GetRequiredService<SeededConnections>();

        await CheckedAsync(api);
        for (var wait = 0; wait < 200 && !check.Finished; wait++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.True(check.Finished);
        Assert.Equal(SeededConnectionCheck.Attempts, check.AttemptsMade);
    }

    [Fact]
    public async Task A_connection_that_already_exists_is_not_checked_again_on_a_restart()
    {
        using var database = new TestDatabaseFile();
        using (var first = new ApiFactory(database, Seed(), testSignIn: true, testServices: Using(new FakeServer(HttpStatusCode.Forbidden))))
        {
            _ = first.Services;
            await CheckedAsync(first);
        }

        var server = new FakeServer(HttpStatusCode.Forbidden);
        using var second = new ApiFactory(database, Seed(), testSignIn: true, testServices: Using(server));

        Assert.Empty(second.Services.GetRequiredService<SeededConnections>().Created);
        Assert.Equal(0, server.Requests);
    }
}
