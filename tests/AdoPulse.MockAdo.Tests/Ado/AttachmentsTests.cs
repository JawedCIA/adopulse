using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-041: what the attachments collector relies on, from routes the mock already serves (F-014): work items with
/// attachments found by WIQL, and read with <c>$expand=relations</c> (no <c>fields</c>) with their type, title,
/// project, and each attachment's date, size, and name.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AttachmentsTests : WorkItemApiTestBase
{
    [Fact]
    public void Some_test_cases_have_attachments()
    {
        Assert.Contains(Store.Items, item => item.Type == "Test Case" && item.AttachedFileCount > 0);
    }

    [Fact]
    public async Task Work_items_with_attachments_changed_since_a_time_are_found_by_wiql()
    {
        var since = Engine.Current.Now.AddDays(-400);
        var ids = await WiqlIdsAsync(
            $"SELECT [System.Id] FROM WorkItems WHERE [System.TeamProject] = @project AND [System.AttachedFileCount] > 0 AND [System.ChangedDate] >= '{Iso(since)}' AND [System.Id] > 0 ORDER BY [System.Id]",
            parameters: "&timePrecision=true");

        Assert.NotEmpty(ids);
        Assert.All(ids, id =>
        {
            var item = Store.Find(id)!;
            Assert.True(item.AttachedFileCount > 0 && item.ChangedDate >= since && item.ProjectName == "Platform");
        });
    }

    [Fact]
    public async Task Expanding_relations_without_fields_gives_type_title_project_and_each_attachments_date_size_and_name()
    {
        var item = Store.Items.First(candidate => candidate.ProjectName == "Platform" && candidate.AttachedFileCount > 0);

        var value = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}&$expand=relations")));

        var fields = value.GetProperty("fields");
        Assert.Equal((item.Type, item.Title, "Platform"), (fields.GetProperty("System.WorkItemType").GetString(),
            fields.GetProperty("System.Title").GetString(), fields.GetProperty("System.TeamProject").GetString()));
        var attachments = value.GetProperty("relations").EnumerateArray().Where(relation => relation.GetProperty("rel").GetString() == "AttachedFile").ToList();
        Assert.Equal(item.AttachedFileCount, attachments.Count);
        Assert.All(attachments, relation =>
        {
            Assert.Matches("/_apis/wit/attachments/[0-9a-f-]{36}$", relation.GetProperty("url").GetString());
            var attributes = relation.GetProperty("attributes");
            Assert.True(attributes.GetProperty("resourceSize").GetInt64() > 0);
            Assert.False(string.IsNullOrEmpty(attributes.GetProperty("name").GetString()));
            Assert.True(attributes.GetProperty("authorizedDate").GetDateTimeOffset() <= Engine.Current.Now);
        });
    }

    [Fact]
    public async Task Test_case_types_carry_the_test_case_reference_name_in_every_process()
    {
        LoadScenario(json => json["collections"]![0]!["workItems"]!["processes"] = new System.Text.Json.Nodes.JsonObject { ["Payments"] = "scrumCustom" });

        foreach (var project in new[] { "Platform", "Payments" })
        {
            var types = Values(await GetJsonAsync($"/DefaultCollection/{project}/_apis/wit/workitemtypes?api-version=7.0"));
            var testCase = Assert.Single(types, type => type.GetProperty("referenceName").GetString() == "Microsoft.VSTS.WorkItemTypes.TestCase");
            Assert.Equal("Test Case", testCase.GetProperty("name").GetString());
        }
    }
}
