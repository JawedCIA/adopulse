using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-051 criterion 2: the platform job's reads: a cheap availability check, and projects in a pending state.</summary>
public sealed class PlatformClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    [Fact]
    public async Task The_check_asks_for_one_project_only()
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(1));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

        await client.CheckReachableAsync("Default Collection", TestContext.Current.CancellationToken);

        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/_apis/projects", uri.AbsolutePath);
        Assert.Contains("%24top=1", uri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Projects_in_a_state_are_read_with_the_state_filter()
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(0));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

        await client.GetProjectsInStateAsync("DefaultCollection", "createPending", TestContext.Current.CancellationToken);

        Assert.Contains("stateFilter=createPending", Assert.Single(fake.Requests).RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_mocks_project_stuck_in_creation_comes_with_its_state_and_last_update()
    {
        using var client = AdoClient.Create(mock.Connection());

        await client.CheckReachableAsync(MockAdoServer.Collection, TestContext.Current.CancellationToken);
        var pending = await client.GetProjectsInStateAsync(MockAdoServer.Collection, "createPending", TestContext.Current.CancellationToken);
        var deleting = await client.GetProjectsInStateAsync(MockAdoServer.Collection, "deleting", TestContext.Current.CancellationToken);

        var project = Assert.Single(pending);
        Assert.Equal(("Migration Sandbox", "createPending"), (project.Name, project.State));
        Assert.NotNull(project.LastUpdateTime);
        Assert.Empty(deleting);
    }
}
