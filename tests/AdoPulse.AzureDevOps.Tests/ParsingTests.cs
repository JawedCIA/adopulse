using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 6: the client reads awkward but plausible responses (tests/fixtures/ado-7.0/chaos).</summary>
public sealed class ParsingTests
{
    private static AdoClient ClientServing(string fixture)
    {
        var json = File.ReadAllText(Path.Combine(RepositoryRoot(), "tests/fixtures/ado-7.0/chaos", fixture));
        return AdoClient.Create(
            new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" },
            transport: new FakeAdo(() => FakeAdo.Json(json)));
    }

    [Fact]
    public async Task Projects_with_unknown_fields_nulls_and_unknown_enum_values_are_read()
    {
        using var client = ClientServing("projects.json");

        var projects = await client.GetProjectsAsync("DefaultCollection", 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, projects.Count);
        Assert.Equal("Platform", projects[0].Name);
        Assert.Equal("someFutureState", projects[0].State);
        Assert.Equal("organization", projects[0].Visibility);
        Assert.Equal(42, projects[0].Revision);
        Assert.Null(projects[0].Description);
        Assert.Null(projects[1].Name);
        Assert.Null(projects[1].State);
        Assert.Null(projects[1].LastUpdateTime);
    }

    [Fact]
    public async Task Pools_keep_unknown_types_as_text_and_nulls_as_null()
    {
        using var client = ClientServing("pools.json");

        var pool = Assert.Single(await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(7, pool.Id);
        Assert.Equal("aFuturePoolType", pool.PoolType);
        Assert.Equal("none, elasticPool", pool.Options);
        Assert.Null(pool.Size);
        Assert.Null(pool.IsHosted);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 678, TimeSpan.Zero), pool.CreatedOn);
    }

    [Fact]
    public async Task Agents_with_nested_requests_missing_fields_and_odd_capabilities_are_read()
    {
        using var client = ClientServing("agents.json");

        var agents = await client.GetAgentsAsync("DefaultCollection", 7, TestContext.Current.CancellationToken);

        Assert.Equal(3, agents.Count);
        var busy = agents[0];
        Assert.Equal("degraded", busy.Status);
        Assert.Equal(9001, busy.AssignedRequest!.RequestId);
        Assert.Null(busy.AssignedRequest.AssignTime);
        Assert.Equal("aFutureResult", busy.AssignedRequest.Result);
        Assert.Equal("CI", busy.AssignedRequest.Definition!.Name);
        Assert.Equal("agent-001", busy.AssignedRequest.ReservedAgent!.Name);
        Assert.Equal("Windows_NT", busy.SystemCapabilities!["Agent.OS"]);
        Assert.Equal("3", busy.SystemCapabilities["Agent.Weird"]);
        Assert.Null(busy.SystemCapabilities["Agent.Missing"]);
        Assert.Null(agents[1].Name);
        Assert.Null(agents[1].Enabled);
        Assert.Null(agents[2].SystemCapabilities);
    }

    [Theory]
    [InlineData("empty.json")]
    [InlineData("no-value.json")]
    public async Task Empty_or_missing_lists_read_as_empty(string fixture)
    {
        using var client = ClientServing(fixture);

        Assert.Empty(await client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_body_that_is_not_json_is_an_invalid_response()
    {
        using var client = AdoClient.Create(
            new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" },
            transport: new FakeAdo(() => FakeAdo.Json("<html>Sign in</html>")));

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("DefaultCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
        Assert.DoesNotContain("<html>", error.Message, StringComparison.Ordinal);
    }

    internal static string RepositoryRoot() =>
        typeof(ParsingTests).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
}
