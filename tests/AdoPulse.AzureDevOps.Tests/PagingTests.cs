using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>Criterion 5: continuation tokens, followed transparently and safely.</summary>
public sealed class PagingTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    [Fact]
    public async Task Every_project_arrives_exactly_once_across_pages_from_the_mock()
    {
        using var client = AdoClient.Create(mock.Connection());

        var projects = await client.GetProjectsAsync(MockAdoServer.Collection, pageSize: 2, TestContext.Current.CancellationToken)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["Payments", "Platform", "Portal"], projects.Select(project => project.Name).Order(StringComparer.Ordinal));
        Assert.Equal(3, projects.Select(project => project.Id).Distinct().Count());
    }

    [Fact]
    public async Task Paging_stops_when_no_token_comes_back()
    {
        var fake = new FakeAdo(() => FakeAdo.Projects(2));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

        var projects = await client.GetProjectsAsync("DefaultCollection", 2, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, projects.Count);
        Assert.Single(fake.Requests);
        Assert.Contains("%24top=2", fake.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_token_is_passed_on_the_next_request()
    {
        var fake = new FakeAdo(
            () => FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":\"11111111-1111-1111-1111-111111111111\"}]}", continuationToken: "next page/2"),
            () => FakeAdo.Projects(1));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

        await client.GetProjectsAsync("DefaultCollection", 1, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken);

        Assert.Contains("continuationToken=next%20page%2F2", fake.Requests[1].RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repeated_token_stops_paging_with_an_error()
    {
        var fake = new FakeAdo(() => FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":\"11111111-1111-1111-1111-111111111111\"}]}", continuationToken: "same"));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

        var error = await Assert.ThrowsAsync<AdoException>(async () =>
            await client.GetProjectsAsync("DefaultCollection", 1, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task Paging_stops_at_the_page_limit()
    {
        var fake = new FakeAdo((_, attempt) => Task.FromResult(
            FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":\"11111111-1111-1111-1111-111111111111\"}]}", continuationToken: $"token-{attempt}")));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" },
            new AdoClientOptions { MaxPages = 4 }, transport: fake);

        var error = await Assert.ThrowsAsync<AdoException>(async () =>
            await client.GetProjectsAsync("DefaultCollection", 1, TestContext.Current.CancellationToken).ToListAsync(TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.InvalidResponse, error.Kind);
        Assert.Equal(4, fake.Requests.Count);
    }

    [Fact]
    public async Task Cancellation_stops_paging()
    {
        var fake = new FakeAdo((_, attempt) => Task.FromResult(
            FakeAdo.Json("{\"count\":1,\"value\":[{\"id\":\"11111111-1111-1111-1111-111111111111\"}]}", continuationToken: $"token-{attempt}")));
        using var client = AdoClient.Create(new AdoConnection { BaseUrl = new Uri("https://ado.example.local/"), AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);
        using var cancel = new CancellationTokenSource();

        var seen = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.GetProjectsAsync("DefaultCollection", 1, cancel.Token))
            {
                if (++seen == 2)
                {
                    await cancel.CancelAsync();
                }
            }
        });

        Assert.Equal(2, fake.Requests.Count);
    }
}
