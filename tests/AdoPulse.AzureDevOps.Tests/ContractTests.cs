using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>
/// Criterion 6: the client's own DTOs (from the 7.0 spec) read what the real mock serves over a real
/// socket. The two never share types, so a field-name mistake in either one shows up here.
/// </summary>
public sealed class ContractTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly string[] _agentStatuses = ["online", "offline"];

    [Fact]
    public async Task Projects_are_read_with_their_fields()
    {
        using var client = AdoClient.Create(mock.Connection());

        var projects = await client.GetProjectsAsync(MockAdoServer.Collection, 100, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, projects.Count);
        Assert.All(projects, project =>
        {
            Assert.NotEqual(Guid.Empty, project.Id);
            Assert.False(string.IsNullOrEmpty(project.Name));
            Assert.Equal("wellFormed", project.State);
            Assert.NotNull(project.LastUpdateTime);
        });
    }

    [Fact]
    public async Task Pools_agents_and_job_requests_are_read_with_their_fields()
    {
        using var client = AdoClient.Create(mock.Connection());

        var pools = await client.GetPoolsAsync(MockAdoServer.Collection, TestContext.Current.CancellationToken);
        var windows = pools.Single(pool => pool.Name == "Windows");
        var agents = await client.GetAgentsAsync(MockAdoServer.Collection, windows.Id, TestContext.Current.CancellationToken);
        var requests = await client.GetJobRequestsAsync(MockAdoServer.Collection, windows.Id, TestContext.Current.CancellationToken);

        Assert.Equal(["Linux", "Windows"], pools.Select(pool => pool.Name).Order(StringComparer.Ordinal));
        Assert.Equal("automation", windows.PoolType);
        Assert.Equal(12, agents.Count);
        Assert.All(agents, agent =>
        {
            Assert.True(agent.Id > 0);
            Assert.False(string.IsNullOrEmpty(agent.Name));
            Assert.Contains(agent.Status, _agentStatuses);
            Assert.NotNull(agent.SystemCapabilities);
            Assert.False(string.IsNullOrEmpty(agent.SystemCapabilities!["Agent.Name"]));
        });
        Assert.All(requests, request => Assert.True(request.RequestId > 0));
    }

    [Fact]
    public async Task A_wrong_pat_is_an_auth_failure()
    {
        using var client = AdoClient.Create(mock.Connection(pat: "not-the-pat"));

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync(MockAdoServer.Collection, TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.AuthFailed, error.Kind);
    }

    [Fact]
    public async Task An_unknown_collection_is_not_found()
    {
        using var client = AdoClient.Create(mock.Connection());

        var error = await Assert.ThrowsAsync<AdoException>(() => client.GetPoolsAsync("NoSuchCollection", TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.NotFound, error.Kind);
    }
}
