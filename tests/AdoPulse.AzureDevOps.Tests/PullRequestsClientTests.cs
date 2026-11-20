using System.Net;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-043 criterion 1: repositories, pull requests by project, and the probe's git area.</summary>
public sealed class PullRequestsClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static (AdoClient Client, FakeAdo Fake) Fake(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var fake = new FakeAdo((request, _) => Task.FromResult(respond(request)));
        var client = AdoClient.Create(
            new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" },
            transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });
        return (client, fake);
    }

    private static async Task<string> FirstProjectAsync(AdoClient client) =>
        (await client.GetProjectsAsync(MockAdoServer.Collection, 10, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;

    [Fact]
    public async Task Repositories_and_pull_requests_are_read_from_the_mock_with_their_review_votes()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = await FirstProjectAsync(client);

        var repositories = await client.GetRepositoriesAsync(MockAdoServer.Collection, project, TestContext.Current.CancellationToken);
        var active = await client.GetPullRequestsAsync(MockAdoServer.Collection, project, "active", 100, 0, TestContext.Current.CancellationToken);
        var completed = await client.GetPullRequestsAsync(MockAdoServer.Collection, project, "completed", 100, 0, TestContext.Current.CancellationToken);

        Assert.NotEmpty(repositories);
        Assert.All(repositories, repository => Assert.False(string.IsNullOrEmpty(repository.Name)));
        Assert.NotEmpty(active);
        Assert.All(active, pr =>
        {
            Assert.Equal("active", pr.Status);
            Assert.Null(pr.ClosedDate);
            Assert.False(string.IsNullOrEmpty(pr.Repository?.Name));
            Assert.All(pr.Reviewers ?? [], reviewer => Assert.Contains(reviewer.Vote, new[] { 10, 5, 0, -5, -10 }));
        });
        Assert.NotEmpty(completed);
        Assert.All(completed, pr => Assert.NotNull(pr.ClosedDate));

        var single = await client.GetPullRequestAsync(MockAdoServer.Collection, project, completed[0].PullRequestId, TestContext.Current.CancellationToken);
        Assert.Equal((completed[0].PullRequestId, "completed"), (single.PullRequestId, single.Status));
        var missing = await Assert.ThrowsAsync<AdoException>(() =>
            client.GetPullRequestAsync(MockAdoServer.Collection, project, 999_999, TestContext.Current.CancellationToken));
        Assert.Equal(AdoErrorKind.NotFound, missing.Kind);
    }

    [Fact]
    public async Task A_page_asks_for_the_status_top_and_skip()
    {
        var (client, fake) = Fake(_ => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using (client)
        {
            await client.GetPullRequestsAsync("Default Collection", "Pay ments", "completed", 100, 200, TestContext.Current.CancellationToken);
        }
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/Pay%20ments/_apis/git/pullrequests", uri.AbsolutePath);
        Assert.Contains("searchCriteria.status=completed", uri.Query, StringComparison.Ordinal);
        Assert.Contains("%24top=100", uri.Query, StringComparison.Ordinal);
        Assert.Contains("%24skip=200", uri.Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "notPermitted")]
    [InlineData(HttpStatusCode.NotFound, "notAvailable")]
    public async Task The_probe_checks_git_through_the_first_projects_repositories(HttpStatusCode status, string expected)
    {
        var paths = new List<string>();
        var (client, _) = Fake(request =>
        {
            paths.Add(request.RequestUri!.AbsolutePath);
            return request.RequestUri.AbsolutePath.EndsWith("/_apis/git/repositories", StringComparison.Ordinal) ? FakeAdo.Status(status) : FakeAdo.Projects(2);
        });
        using (client)
        {
            var report = await CapabilityProbe.RunAsync(client, ["DefaultCollection"], TestContext.Current.CancellationToken);

            Assert.Equal(expected, report.Areas.Single(area => area.Area == "git").Status);
        }
        Assert.Contains("/tfs/DefaultCollection/p0/_apis/git/repositories", paths);
    }
}
