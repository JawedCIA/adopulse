using System.Net;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

[Trait("Category", "Integration")]
public sealed class WorkItemsTests : WorkItemApiTestBase
{
    private static readonly string[] _defaultFields =
    [
        "System.AreaPath", "System.ChangedDate", "System.CreatedDate", "System.IterationPath",
        "System.State", "System.TeamProject", "System.Title", "System.WorkItemType",
    ];

    private static readonly string[] _attachmentAttributes =
        ["authorizedDate", "id", "name", "resourceCreatedDate", "resourceModifiedDate", "resourceSize", "revisedDate"];

    private WorkItemState WithAttachments(int minimum = 1) =>
        Store.Items.First(item => item.AttachedFileCount >= minimum && item.Revisions.Count(revision => revision.State is not null) >= 2);

    private static string Ids(IEnumerable<int> ids) => string.Join(',', ids);

    [Fact]
    public async Task The_list_returns_up_to_200_ids_and_refuses_more()
    {
        var ok = Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={Ids(Enumerable.Range(1, 200))}"));
        using var tooMany = await GetAsync($"{Collection}/wit/workitems?ids={Ids(Enumerable.Range(1, 201))}");

        Assert.Equal(Enumerable.Range(1, 200), ok.Select(item => item.GetProperty("id").GetInt32()));
        var error = await AdoErrorAssert.IsAdoErrorAsync(tooMany, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderTooManyWorkItemIds", error.GetProperty("typeKey").GetString());
        Assert.Contains("201", error.GetProperty("message").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Requested_fields_are_returned_in_the_requested_id_order()
    {
        int[] ids = [42, 7, 1500];

        var values = Values(await GetJsonAsync(
            $"{Collection}/wit/workitems?ids={Ids(ids)}&fields=System.Id,System.TeamProject,System.WorkItemType,System.State,System.ChangedDate"));

        Assert.Equal(ids, values.Select(value => value.GetProperty("id").GetInt32()));
        Assert.All(values, value =>
        {
            var item = Store.Find(value.GetProperty("id").GetInt32())!;
            var fields = value.GetProperty("fields");
            Assert.Equal(["System.ChangedDate", "System.Id", "System.State", "System.TeamProject", "System.WorkItemType"],
                fields.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
            Assert.Equal(item.Id, fields.GetProperty("System.Id").GetInt32());
            Assert.Equal(item.ProjectName, fields.GetProperty("System.TeamProject").GetString());
            Assert.Equal(item.Type, fields.GetProperty("System.WorkItemType").GetString());
            Assert.Equal(item.State, fields.GetProperty("System.State").GetString());
            Assert.Equal(item.ChangedDate, Date(fields.GetProperty("System.ChangedDate")));
            Assert.Equal(item.Rev, value.GetProperty("rev").GetInt32());
            Assert.Equal($"http://localhost/DefaultCollection/_apis/wit/workItems/{item.Id}", value.GetProperty("url").GetString());
            Assert.False(value.TryGetProperty("relations", out _));
            Assert.False(value.TryGetProperty("_links", out _));
        });
    }

    [Fact]
    public async Task Without_fields_the_list_returns_the_default_fields()
    {
        var item = Store.Find(10)!;

        var value = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids=10")));

        var fields = value.GetProperty("fields");
        Assert.Equal(_defaultFields, fields.EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
        Assert.Equal(item.ProjectName, fields.GetProperty("System.AreaPath").GetString());
        Assert.Equal(item.ProjectName, fields.GetProperty("System.IterationPath").GetString());
        Assert.Equal(item.Title, fields.GetProperty("System.Title").GetString());
        Assert.Equal(item.CreatedDate, Date(fields.GetProperty("System.CreatedDate")));
    }

    [Fact]
    public async Task Attachments_appear_as_attached_file_relations_only_when_relations_are_expanded()
    {
        var item = WithAttachments(minimum: 2);
        var plain = Store.Items.First(candidate => candidate.AttachedFileCount == 0);

        var values = Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id},{plain.Id}&$expand=relations"));
        var unexpanded = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}")));

        var relations = values[0].GetProperty("relations").EnumerateArray().ToList();
        var attached = item.Revisions.Where(revision => revision.Attachment is not null).ToList();
        Assert.Equal(item.AttachedFileCount, relations.Count);
        for (var index = 0; index < relations.Count; index++)
        {
            var relation = relations[index];
            var file = attached[index].Attachment!;
            var attributes = relation.GetProperty("attributes");
            Assert.Equal("AttachedFile", relation.GetProperty("rel").GetString());
            Assert.Equal($"http://localhost/DefaultCollection/_apis/wit/attachments/{file.FileId}", relation.GetProperty("url").GetString());
            Assert.Equal(_attachmentAttributes, attributes.EnumerateObject().Select(attribute => attribute.Name).Order(StringComparer.Ordinal));
            Assert.Equal(file.ResourceCreatedDate, Date(attributes.GetProperty("resourceCreatedDate")));
            Assert.Equal(file.ResourceModifiedDate, Date(attributes.GetProperty("resourceModifiedDate")));
            Assert.Equal(attached[index].ChangedDate, Date(attributes.GetProperty("authorizedDate")));
            Assert.Equal("9999-01-01T00:00:00Z", attributes.GetProperty("revisedDate").GetString());
            Assert.Equal(file.Id, attributes.GetProperty("id").GetInt32());
            Assert.Equal(file.Size, attributes.GetProperty("resourceSize").GetInt64());
            Assert.Equal(file.Name, attributes.GetProperty("name").GetString());
        }
        Assert.False(values[1].TryGetProperty("relations", out _));
        Assert.False(unexpanded.TryGetProperty("relations", out _));
        Assert.Equal(_defaultFields, values[0].GetProperty("fields").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Expand_all_adds_every_field_relations_and_links()
    {
        var item = WithAttachments();

        var value = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}&$expand=all")));
        var fieldsOnly = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}&$expand=fields")));
        var linksOnly = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}&$expand=links")));

        var fields = value.GetProperty("fields");
        Assert.Equal(item.Id, fields.GetProperty("System.Id").GetInt32());
        Assert.Equal(item.Rev, fields.GetProperty("System.Rev").GetInt32());
        Assert.Equal(item.AttachedFileCount, fields.GetProperty("System.AttachedFileCount").GetInt32());
        Assert.Equal(item.AttachedFileCount, value.GetProperty("relations").GetArrayLength());
        var url = $"http://localhost/DefaultCollection/_apis/wit/workItems/{item.Id}";
        Assert.Equal(url, value.GetProperty("_links").GetProperty("self").GetProperty("href").GetString());
        Assert.Equal($"{url}/updates", value.GetProperty("_links").GetProperty("workItemUpdates").GetProperty("href").GetString());
        // Every field the mock serves, System.ChangedBy (F-050) among them, as in Learn's expanded sample.
        Assert.Equal(12, fieldsOnly.GetProperty("fields").EnumerateObject().Count());
        Assert.True(fieldsOnly.GetProperty("fields").TryGetProperty("System.ChangedBy", out _));
        Assert.False(fieldsOnly.TryGetProperty("relations", out _));
        Assert.True(linksOnly.TryGetProperty("_links", out _));
        Assert.False(linksOnly.TryGetProperty("relations", out _));
    }

    [Fact]
    public async Task As_of_returns_the_work_item_as_it_was()
    {
        var item = WithAttachments();
        var first = item.Revisions[0];

        var then = Assert.Single(Values(await GetJsonAsync(
            $"{Collection}/wit/workitems?ids={item.Id}&$expand=all&asOf={Uri.EscapeDataString(Iso(first.ChangedDate))}")));
        using var before = await GetAsync($"{Collection}/wit/workitems?ids={item.Id}&asOf={Uri.EscapeDataString(Iso(first.ChangedDate.AddSeconds(-1)))}");

        Assert.Equal(1, then.GetProperty("rev").GetInt32());
        Assert.Equal(first.State, then.GetProperty("fields").GetProperty("System.State").GetString());
        Assert.Equal(0, then.GetProperty("fields").GetProperty("System.AttachedFileCount").GetInt32());
        Assert.False(then.TryGetProperty("relations", out _));
        await AdoErrorAssert.IsAdoErrorAsync(before, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Unknown_ids_fail_the_request_unless_the_error_policy_omits_them()
    {
        var unknown = Store.Items.Count + 1;

        using var failed = await GetAsync($"{Collection}/wit/workitems?ids=1,{unknown}");
        var omitted = Values(await GetJsonAsync($"{Collection}/wit/workitems?ids=1,{unknown},0,2&errorPolicy=Omit"));

        var error = await AdoErrorAssert.IsAdoErrorAsync(failed, HttpStatusCode.NotFound);
        Assert.Equal("PlaceholderWorkItemNotFound", error.GetProperty("typeKey").GetString());
        Assert.Contains(unknown.ToString(System.Globalization.CultureInfo.InvariantCulture), error.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal([1, 2], omitted.Select(value => value.GetProperty("id").GetInt32()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ids=")]
    [InlineData("ids=abc")]
    [InlineData("ids=1,,2")]
    [InlineData("ids=-1")]
    [InlineData("ids=1&$expand=everything")]
    [InlineData("ids=1&errorPolicy=ignore")]
    [InlineData("ids=1&fields=System.Bogus")]
    [InlineData("ids=1&fields=State")]
    [InlineData("ids=1&asOf=yesterday")]
    public async Task Invalid_list_parameters_return_an_ado_400(string query)
    {
        using var response = await GetAsync($"{Collection}/wit/workitems?{query}");

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderInvalidParameter", error.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task Updates_have_one_entry_per_revision_with_attached_file_additions()
    {
        var item = WithAttachments(minimum: 2);

        var updates = Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates"));

        Assert.Equal(item.Rev, updates.Length);
        for (var index = 0; index < updates.Length; index++)
        {
            var update = updates[index];
            var revision = item.Revisions[index];
            var user = Store.Users[revision.UserIndex];
            var revisedDate = index + 1 < item.Rev ? Iso(item.Revisions[index + 1].ChangedDate) : "9999-01-01T00:00:00Z";
            Assert.Equal(index + 1, update.GetProperty("id").GetInt32());
            Assert.Equal(item.Id, update.GetProperty("workItemId").GetInt32());
            Assert.Equal(revision.Rev, update.GetProperty("rev").GetInt32());
            Assert.Equal(revisedDate, update.GetProperty("revisedDate").GetString());
            Assert.Equal(user.DisplayName, update.GetProperty("revisedBy").GetProperty("displayName").GetString());
            Assert.Equal(user.UniqueName, update.GetProperty("revisedBy").GetProperty("uniqueName").GetString());
            Assert.Equal(user.Id, update.GetProperty("revisedBy").GetProperty("id").GetGuid());
            Assert.Equal($"http://localhost/DefaultCollection/{item.ProjectId}/_apis/wit/workItems/{item.Id}/updates/{index + 1}",
                update.GetProperty("url").GetString());

            var fields = update.GetProperty("fields");
            Assert.Equal(revision.Rev, fields.GetProperty("System.Rev").GetProperty("newValue").GetInt32());
            Assert.Equal(revision.ChangedDate, Date(fields.GetProperty("System.ChangedDate").GetProperty("newValue")));
            Assert.Equal(revisedDate, fields.GetProperty("System.RevisedDate").GetProperty("newValue").GetString());
            if (index == 0)
            {
                Assert.Equal(item.Id, fields.GetProperty("System.Id").GetProperty("newValue").GetInt32());
                Assert.Equal(item.Type, fields.GetProperty("System.WorkItemType").GetProperty("newValue").GetString());
                Assert.Equal(item.ProjectName, fields.GetProperty("System.TeamProject").GetProperty("newValue").GetString());
                Assert.Equal(revision.ChangedDate, Date(fields.GetProperty("System.CreatedDate").GetProperty("newValue")));
                Assert.False(fields.GetProperty("System.State").TryGetProperty("oldValue", out _));
            }
            else
            {
                Assert.Equal(revision.Rev - 1, fields.GetProperty("System.Rev").GetProperty("oldValue").GetInt32());
                Assert.Equal(item.Revisions[index - 1].ChangedDate, Date(fields.GetProperty("System.ChangedDate").GetProperty("oldValue")));
                Assert.False(fields.TryGetProperty("System.Id", out _));
            }

            if (revision.State is { } state)
            {
                Assert.Equal(state, fields.GetProperty("System.State").GetProperty("newValue").GetString());
                if (index > 0)
                {
                    Assert.Equal(item.StateAt(index), fields.GetProperty("System.State").GetProperty("oldValue").GetString());
                }
            }
            else
            {
                Assert.False(fields.TryGetProperty("System.State", out _));
            }

            if (revision.Attachment is { } file)
            {
                var added = Assert.Single(update.GetProperty("relations").GetProperty("added").EnumerateArray());
                Assert.Equal("AttachedFile", added.GetProperty("rel").GetString());
                Assert.Equal(file.ResourceCreatedDate, Date(added.GetProperty("attributes").GetProperty("resourceCreatedDate")));
                Assert.Equal(file.Id, added.GetProperty("attributes").GetProperty("id").GetInt32());
                Assert.Equal(revision.ChangedDate, Date(added.GetProperty("attributes").GetProperty("authorizedDate")));
            }
            else
            {
                Assert.False(update.TryGetProperty("relations", out _));
            }
        }
        Assert.Equal(item.AttachedFileCount, updates.Count(update => update.TryGetProperty("relations", out _)));
    }

    [Fact]
    public async Task Attachments_added_by_the_running_simulation_show_up_in_updates()
    {
        var start = Engine.Current.Now;
        Engine.Advance(TimeSpan.FromHours(3));
        var item = Store.Items.First(candidate => candidate.Revisions.Any(revision => revision.Attachment is not null && revision.ChangedDate > start));
        var revision = item.Revisions.First(candidate => candidate.Attachment is not null && candidate.ChangedDate > start);

        var updates = Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates"));

        var update = updates[revision.Rev - 1];
        var added = Assert.Single(update.GetProperty("relations").GetProperty("added").EnumerateArray());
        Assert.Equal(revision.Attachment!.ResourceCreatedDate, Date(added.GetProperty("attributes").GetProperty("resourceCreatedDate")));
        Assert.Equal(revision.ChangedDate, Date(update.GetProperty("fields").GetProperty("System.ChangedDate").GetProperty("newValue")));
        Assert.Equal("9999-01-01T00:00:00Z", updates[^1].GetProperty("revisedDate").GetString());
    }

    [Fact]
    public async Task Updates_honor_top_and_skip()
    {
        var item = WithAttachments(minimum: 2);

        var page = Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates?$skip=1&$top=2"));

        Assert.Equal([2, 3], page.Select(update => update.GetProperty("id").GetInt32()));
    }

    [Theory]
    [InlineData("999999", HttpStatusCode.NotFound, "PlaceholderWorkItemNotFound")]
    [InlineData("abc", HttpStatusCode.NotFound, "PlaceholderWorkItemNotFound")]
    [InlineData("1?$top=0", HttpStatusCode.BadRequest, "PlaceholderInvalidParameter")]
    [InlineData("1?$skip=-1", HttpStatusCode.BadRequest, "PlaceholderInvalidParameter")]
    public async Task Update_errors_are_ado_errors(string path, HttpStatusCode status, string typeKey)
    {
        var (id, query) = path.Contains('?', StringComparison.Ordinal) ? (path[..path.IndexOf('?', StringComparison.Ordinal)], path[path.IndexOf('?', StringComparison.Ordinal)..]) : (path, "");

        using var response = await GetAsync($"{Collection}/wit/workItems/{id}/updates{query}");

        var error = await AdoErrorAssert.IsAdoErrorAsync(response, status);
        Assert.Equal(typeKey, error.GetProperty("typeKey").GetString());
    }

    [Fact]
    public void Every_seeded_attachment_is_added_by_exactly_one_update()
    {
        var store = Store;

        var added = store.Items.SelectMany(item => item.Revisions).Where(revision => revision.Attachment is not null)
            .Select(revision => revision.Attachment!.Id).ToList();

        Assert.Equal(added.Count, added.Distinct().Count());
        Assert.Equal(store.Items.Sum(item => item.AttachedFileCount), added.Count);
        Assert.True(added.Count > 100, $"Only {added.Count} attachments were seeded.");
    }
}
