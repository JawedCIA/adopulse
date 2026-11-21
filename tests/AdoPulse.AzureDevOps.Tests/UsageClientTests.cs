using System.Text.Json;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-050 criterion 1: who did what, read from documented 7.0 shapes: ChangedBy, requestedFor, createdBy, pushedBy.</summary>
public sealed class UsageClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(FakeAdo fake) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake);

    [Fact]
    public async Task Pushes_are_read_per_repository_from_a_time_a_page_at_a_time()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"pushId\":21,\"date\":\"2026-11-21T09:30:00Z\",\"pushedBy\":{\"id\":\"d291b0c4-a05c-4ea6-8df1-4b41d5f39eff\"," +
            "\"displayName\":\"Jamal Hartnett\",\"uniqueName\":\"fabrikamfiber4@hotmail.com\"}}]}"));
        using var client = Fake(fake);

        var pushes = await client.GetPushesAsync("Default Collection", "My Project", Guid.Parse("11111111-2222-3333-4444-555555555555"),
            new DateTimeOffset(2026, 11, 21, 9, 0, 0, TimeSpan.Zero), top: 100, skip: 200, TestContext.Current.CancellationToken);

        var push = Assert.Single(pushes);
        Assert.Equal((21, new DateTimeOffset(2026, 11, 21, 9, 30, 0, TimeSpan.Zero), "d291b0c4-a05c-4ea6-8df1-4b41d5f39eff", "Jamal Hartnett", "fabrikamfiber4@hotmail.com"),
            (push.PushId, push.Date, push.PushedBy!.Id, push.PushedBy.DisplayName, push.PushedBy.UniqueName));
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/My%20Project/_apis/git/repositories/11111111-2222-3333-4444-555555555555/pushes", uri.AbsolutePath);
        var query = Uri.UnescapeDataString(uri.Query);
        Assert.Contains("searchCriteria.fromDate=2026-11-21T09:00:00.0000000Z", query, StringComparison.Ordinal);
        Assert.Contains("$top=100", query, StringComparison.Ordinal);
        Assert.Contains("$skip=200", query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"{""id"":""abc"",""displayName"":""Jamal Hartnett"",""uniqueName"":""fabrikam\\jamal""}", "abc", "Jamal Hartnett", @"fabrikam\jamal")]
    [InlineData("{\"displayName\":\"Only A Name\"}", null, "Only A Name", null)]
    [InlineData("\"Johnnie McLeod <fabrikamfiber2@hotmail.com>\"", null, null, null)]
    [InlineData("null", null, null, null)]
    public void An_identity_field_is_read_only_when_it_is_an_identity_object(string json, string? id, string? name, string? account)
    {
        var identity = IdentityRef.From(JsonDocument.Parse(json).RootElement);

        Assert.Equal((id, name, account), (identity?.Id, identity?.DisplayName, identity?.UniqueName));
    }

    [Fact]
    public async Task The_mock_names_who_changed_a_work_item_requested_a_build_opened_a_pull_request_and_pushed()
    {
        using var client = AdoClient.Create(mock.Connection());
        var token = TestContext.Current.CancellationToken;
        const string project = "Platform";

        var ids = await client.QueryWiqlAsync(MockAdoServer.Collection, project,
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project ORDER BY [System.Id]", 5, false, token);
        var items = await client.GetWorkItemsAsync(MockAdoServer.Collection, ids, ["System.ChangedBy", "System.ChangedDate"], token);
        var builds = new List<Build>();
        await foreach (var build in client.GetBuildsAsync(MockAdoServer.Collection, project, "completed", null, 20, token))
        {
            builds.Add(build);
            if (builds.Count == 20)
            {
                break;
            }
        }
        var pullRequests = await client.GetPullRequestsAsync(MockAdoServer.Collection, project, "active", 20, 0, token);
        var repository = (await client.GetRepositoriesAsync(MockAdoServer.Collection, project, token))[0];
        var pushes = await client.GetPushesAsync(MockAdoServer.Collection, project, repository.Id, DateTimeOffset.UtcNow.AddDays(-30), 100, 0, token);

        Assert.All(items, item => Assert.StartsWith("Mock User ", IdentityRef.From(item.Fields!["System.ChangedBy"])!.DisplayName, StringComparison.Ordinal));
        Assert.All(builds, build => Assert.False(string.IsNullOrEmpty(build.RequestedFor?.Id)));
        Assert.All(pullRequests, pr => Assert.StartsWith(@"MOCK\user", pr.CreatedBy?.UniqueName, StringComparison.Ordinal));
        Assert.NotEmpty(pushes);
        Assert.All(pushes, push => Assert.False(string.IsNullOrEmpty(push.PushedBy?.Id)));
    }
}
