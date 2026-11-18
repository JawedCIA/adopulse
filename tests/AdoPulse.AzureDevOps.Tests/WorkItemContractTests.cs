using System.Text.Json;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-040: work item types, states, WIQL, and work item reads with the client's own DTOs from the real mock.</summary>
public sealed class WorkItemContractTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly string[] _categories = ["Proposed", "InProgress", "Resolved", "Completed", "Removed"];

    [Fact]
    public async Task Types_and_their_states_with_categories_are_read()
    {
        using var client = AdoClient.Create(mock.Connection());

        var types = await client.GetWorkItemTypesAsync(MockAdoServer.Collection, "Platform", TestContext.Current.CancellationToken);
        var bug = types.Single(type => type.Name == "Bug");
        var states = await client.GetWorkItemTypeStatesAsync(MockAdoServer.Collection, "Platform", "User Story", TestContext.Current.CancellationToken);

        Assert.Equal(6, types.Count);
        Assert.Equal("Microsoft.VSTS.WorkItemTypes.Bug", bug.ReferenceName);
        Assert.False(bug.IsDisabled);
        Assert.Equal(["New", "Active", "Resolved", "Closed", "Removed"], states.Select(state => state.Name));
        Assert.All(states, state => Assert.Contains(state.Category, _categories));
    }

    [Fact]
    public async Task Wiql_pages_by_id_and_items_are_read_with_their_fields()
    {
        using var client = AdoClient.Create(mock.Connection());
        const string Query = "SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.Id] > {0} ORDER BY [System.Id]";

        var first = await client.QueryWiqlAsync(MockAdoServer.Collection, "Platform", string.Format(System.Globalization.CultureInfo.InvariantCulture, Query, 0), 10, false, TestContext.Current.CancellationToken);
        var second = await client.QueryWiqlAsync(MockAdoServer.Collection, "Platform", string.Format(System.Globalization.CultureInfo.InvariantCulture, Query, first[^1]), 10, false, TestContext.Current.CancellationToken);
        var items = await client.GetWorkItemsAsync(
            MockAdoServer.Collection, [.. first, 999_999], ["System.Id", "System.TeamProject", "System.WorkItemType", "System.State", "System.ChangedDate"],
            TestContext.Current.CancellationToken);

        Assert.Equal(10, first.Count);
        Assert.Equal(first.Order(), first);
        Assert.True(second[0] > first[^1]);
        // The unknown id is left out, not an error.
        Assert.Equal(first, items.Select(item => item.Id));
        Assert.All(items, item =>
        {
            Assert.Equal("Platform", item.Fields!["System.TeamProject"].GetString());
            Assert.False(string.IsNullOrEmpty(item.Fields["System.WorkItemType"].GetString()));
            Assert.False(string.IsNullOrEmpty(item.Fields["System.State"].GetString()));
            Assert.Equal(JsonValueKind.String, item.Fields["System.ChangedDate"].ValueKind);
        });
    }
}
