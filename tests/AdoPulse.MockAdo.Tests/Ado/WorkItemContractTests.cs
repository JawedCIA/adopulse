using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>Work item responses (F-014) match their Learn 7.0 definitions; every field the mock leaves out is a listed open question.</summary>
[Trait("Category", "Integration")]
public sealed class WorkItemContractTests : WorkItemApiTestBase
{
    private static readonly string[] _definitions =
    [
        "WorkItemQueryResult", "WorkItemFieldReference", "WorkItemQuerySortColumn", "WorkItemReference", "WorkItem",
        "WorkItemRelation", "WorkItemUpdate", "WorkItemRelationUpdates", "WorkItemFieldUpdate", "IdentityReference",
    ];

    private readonly ContractChecker _checker = new();

    private async Task<Dictionary<string, List<JsonElement>>> SampleResponsesAsync()
    {
        Engine.Advance(TimeSpan.FromHours(1));
        var item = Store.Items.First(candidate => candidate.AttachedFileCount > 0 && candidate.Rev > 2);
        var result = await WiqlJsonAsync(
            "SELECT [System.Id], [System.State] FROM WorkItems WHERE [System.TeamProject] = @project ORDER BY [System.ChangedDate] DESC",
            parameters: "&$top=50");
        var workItems = Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id},1,2&$expand=all"));
        var updates = Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates"));

        return new()
        {
            ["WorkItemQueryResult"] = [result],
            ["WorkItemFieldReference"] = [.. result.GetProperty("columns").EnumerateArray()],
            ["WorkItemQuerySortColumn"] = [.. result.GetProperty("sortColumns").EnumerateArray()],
            ["WorkItemReference"] = [.. result.GetProperty("workItems").EnumerateArray()],
            ["WorkItem"] = [.. workItems],
            ["WorkItemRelation"] =
            [
                .. workItems.Where(value => value.TryGetProperty("relations", out _)).SelectMany(value => value.GetProperty("relations").EnumerateArray()),
                .. updates.Where(value => value.TryGetProperty("relations", out _)).SelectMany(value => value.GetProperty("relations").GetProperty("added").EnumerateArray()),
            ],
            ["WorkItemUpdate"] = [.. updates],
        };
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions()
    {
        var samples = await SampleResponsesAsync();

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => _checker.Check(item, sample.Key))).ToList();

        Assert.All(samples, sample => Assert.NotEmpty(sample.Value));
        Assert.Empty(violations);
    }

    [Fact]
    public async Task Field_updates_use_only_the_learn_property_names()
    {
        var samples = await SampleResponsesAsync();
        var allowed = _checker.PropertiesOf("WorkItemFieldUpdate");

        var fieldUpdates = samples["WorkItemUpdate"].SelectMany(update => update.GetProperty("fields").EnumerateObject()).ToList();

        Assert.NotEmpty(fieldUpdates);
        Assert.All(fieldUpdates, field =>
        {
            Assert.Equal(JsonValueKind.Object, field.Value.ValueKind);
            Assert.All(field.Value.EnumerateObject(), property => Assert.Contains(property.Name, allowed));
            Assert.All(field.Value.EnumerateObject(), property => Assert.NotEqual(JsonValueKind.Null, property.Value.ValueKind));
        });
    }

    [Fact]
    public async Task Fields_the_mock_leaves_out_are_listed_as_open_questions()
    {
        var samples = await SampleResponsesAsync();
        var emitted = Emitted(samples);
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];

        var unlisted = _definitions
            .SelectMany(definition => _checker.PropertiesOf(definition)
                .Where(property => !emitted.Contains($"{definition}.{property}"))
                .Select(property => $"{definition}.{property}"))
            .Where(field => !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(unlisted);
    }

    private static HashSet<string> Emitted(Dictionary<string, List<JsonElement>> samples)
    {
        var nested = new Dictionary<string, string>
        {
            ["field"] = "WorkItemFieldReference",
            ["revisedBy"] = "IdentityReference",
            ["relations"] = "WorkItemRelationUpdates",
        };
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        void Visit(JsonElement item, string definition)
        {
            foreach (var property in item.EnumerateObject())
            {
                emitted.Add($"{definition}.{property.Name}");
                if (nested.TryGetValue(property.Name, out var child) && property.Value.ValueKind == JsonValueKind.Object)
                {
                    Visit(property.Value, child);
                }
            }
        }
        foreach (var (definition, items) in samples)
        {
            items.ForEach(item => Visit(item, definition));
        }
        foreach (var field in samples["WorkItemUpdate"].SelectMany(update => update.GetProperty("fields").EnumerateObject()))
        {
            Visit(field.Value, "WorkItemFieldUpdate");
        }
        return emitted;
    }
}
