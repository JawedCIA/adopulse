using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-076 criterion 1: the inventory's reads, Definitions - List and Commits - Get Commits (api-version 7.0).</summary>
public sealed class InventoryClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(FakeAdo fake) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

    [Fact]
    public async Task Commits_are_asked_for_at_most_n_after_a_time()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"commitId\":\"3104bd0b0accbc74278fe6880e53215f6b93a5cd\",\"author\":{\"name\":\"Norman Paulk\",\"date\":\"2018-06-15T17:05:18Z\"}," +
            "\"committer\":{\"name\":\"Norman Paulk\",\"date\":\"2018-06-15T17:05:18Z\"},\"comment\":\"Added file debug.log\"}]}"));
        using var client = Fake(fake);

        var commits = await client.GetCommitsAsync("Default Collection", "My Project", Guid.Parse("11111111-2222-3333-4444-555555555555"),
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), top: 5, TestContext.Current.CancellationToken);

        var commit = Assert.Single(commits);
        Assert.Equal(("3104bd0b0accbc74278fe6880e53215f6b93a5cd", new DateTimeOffset(2018, 6, 15, 17, 5, 18, TimeSpan.Zero)),
            (commit.CommitId, commit.Committer!.Date));
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/git/repositories/11111111-2222-3333-4444-555555555555/commits", uri.AbsolutePath);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("searchCriteria.fromDate=2026-06-01T00:00:00.0000000Z", query, StringComparison.Ordinal);
        Assert.Contains("searchCriteria.$top=5", query, StringComparison.Ordinal);
        Assert.Contains("api-version=7.0", query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_mock_gives_a_projects_definitions_and_a_repositorys_recent_commits()
    {
        using var client = AdoClient.Create(mock.Connection());
        var since = DateTimeOffset.UtcNow.AddDays(-180);

        var definitions = new List<Dtos.BuildDefinitionReference>();
        await foreach (var definition in client.GetBuildDefinitionsAsync("DefaultCollection", "Platform", 100, TestContext.Current.CancellationToken))
        {
            definitions.Add(definition);
        }
        var repository = (await client.GetRepositoriesAsync("DefaultCollection", "Platform", TestContext.Current.CancellationToken))[0];
        var commits = await client.GetCommitsAsync("DefaultCollection", "Platform", repository.Id, since, top: 5, TestContext.Current.CancellationToken);

        Assert.NotEmpty(definitions);
        Assert.All(definitions, definition => Assert.False(string.IsNullOrEmpty(definition.Name)));
        Assert.InRange(commits.Count, 1, 5);
        Assert.All(commits, commit => Assert.True(commit.Committer?.Date > since));
    }
}
