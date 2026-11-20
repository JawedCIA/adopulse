using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-041 criterion 1: work items read with their relations, for their attachments.</summary>
public sealed class AttachmentsClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    [Fact]
    public async Task Work_items_come_with_their_attachments_date_size_and_name_from_the_mock()
    {
        using var client = AdoClient.Create(mock.Connection());
        var project = (await client.GetProjectsAsync(MockAdoServer.Collection, 10, TestContext.Current.CancellationToken)
            .FirstAsync(TestContext.Current.CancellationToken)).Name!;
        var ids = await client.QueryWiqlAsync(MockAdoServer.Collection, project,
            "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AttachedFileCount] > 0 ORDER BY [System.Id]",
            200, false, TestContext.Current.CancellationToken);

        var items = await client.GetWorkItemsWithRelationsAsync(MockAdoServer.Collection, ids, TestContext.Current.CancellationToken);

        Assert.NotEmpty(items);
        Assert.All(items, item =>
        {
            Assert.False(string.IsNullOrEmpty(item.Fields!["System.Title"].GetString()));
            var attachments = (item.Relations ?? []).Where(relation => relation.Rel == "AttachedFile").ToList();
            Assert.NotEmpty(attachments);
            Assert.All(attachments, attachment =>
            {
                Assert.NotNull(attachment.Url);
                Assert.True(attachment.Attributes!["resourceSize"].GetInt64() > 0);
                Assert.True(attachment.Attributes["authorizedDate"].GetDateTimeOffset() > DateTimeOffset.MinValue);
            });
        });
    }

    [Fact]
    public async Task Relations_are_asked_for_without_fields_and_at_most_200_ids_at_a_time()
    {
        var fake = new FakeAdo((_, _) => Task.FromResult(FakeAdo.Json("{\"count\":0,\"value\":[]}")));
        using (var client = AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask }))
        {
            await client.GetWorkItemsWithRelationsAsync("DefaultCollection", [1, 2], TestContext.Current.CancellationToken);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                client.GetWorkItemsWithRelationsAsync("DefaultCollection", [.. Enumerable.Range(1, 201)], TestContext.Current.CancellationToken));
        }
        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/DefaultCollection/_apis/wit/workitems", uri.AbsolutePath);
        Assert.Contains("ids=1,2", Uri.UnescapeDataString(uri.Query), StringComparison.Ordinal);
        Assert.Contains("%24expand=relations", uri.Query, StringComparison.Ordinal);
        Assert.Contains("errorPolicy=omit", uri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("fields=", uri.Query, StringComparison.Ordinal);
    }
}
