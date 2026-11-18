using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Contract;
using AdoPulse.MockAdo.Tests.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-040: Work Item Types - List and Work Item Type States - List, per project process: Agile by default,
/// and a Scrum project with a custom type and a custom state.
/// </summary>
[Trait("Category", "Integration")]
public sealed class WorkItemTypesTests : WorkItemApiTestBase
{
    private const string Types = "/DefaultCollection/Platform/_apis/wit/workitemtypes?api-version=7.0";
    private const string ScrumTypes = "/DefaultCollection/Payments/_apis/wit/workitemtypes?api-version=7.0";

    private readonly ContractChecker _checker = new();

    private void LoadWithScrumPayments() =>
        LoadScenario(json => json["collections"]![0]!["workItems"]!["processes"] = new JsonObject { ["Payments"] = "scrumCustom" });

    private static Dictionary<string, string?> States(JsonElement type) =>
        type.GetProperty("states").EnumerateArray().ToDictionary(
            state => state.GetProperty("name").GetString()!,
            state => state.GetProperty("category").GetString());

    [Fact]
    public async Task An_agile_project_lists_its_types_with_states_and_categories()
    {
        var envelope = await GetJsonAsync(Types);
        var types = Values(envelope);

        Assert.Equal(types.Length, envelope.GetProperty("count").GetInt32());
        Assert.Equal(
            ["Bug", "Epic", "Feature", "Task", "Test Case", "User Story"],
            types.Select(type => type.GetProperty("name").GetString()).Order());
        var story = types.Single(type => type.GetProperty("name").GetString() == "User Story");
        Assert.Equal("Microsoft.VSTS.WorkItemTypes.UserStory", story.GetProperty("referenceName").GetString());
        Assert.False(story.GetProperty("isDisabled").GetBoolean());
        Assert.Equal(
            new Dictionary<string, string?>
            {
                ["New"] = "Proposed",
                ["Active"] = "InProgress",
                ["Resolved"] = "Resolved",
                ["Closed"] = "Completed",
                ["Removed"] = "Removed",
            },
            States(story));
        var testCase = types.Single(type => type.GetProperty("name").GetString() == "Test Case");
        Assert.Equal(
            new Dictionary<string, string?> { ["Design"] = "Proposed", ["Ready"] = "InProgress", ["Closed"] = "Completed" },
            States(testCase));
    }

    [Fact]
    public async Task A_scrum_project_lists_its_own_types_including_a_custom_type_and_state()
    {
        LoadWithScrumPayments();

        var types = Values(await GetJsonAsync(ScrumTypes));

        Assert.Equal(
            ["Bug", "Change Request", "Epic", "Feature", "Product Backlog Item", "Task", "Test Case"],
            types.Select(type => type.GetProperty("name").GetString()).Order());
        var backlogItem = types.Single(type => type.GetProperty("name").GetString() == "Product Backlog Item");
        Assert.Equal(
            new Dictionary<string, string?> { ["New"] = "Proposed", ["Committed"] = "InProgress", ["Done"] = "Completed", ["Removed"] = "Removed" },
            States(backlogItem));
        var task = types.Single(type => type.GetProperty("name").GetString() == "Task");
        Assert.Equal(new Dictionary<string, string?> { ["To Do"] = "Proposed", ["Done"] = "Completed" }, States(task));
        var custom = types.Single(type => type.GetProperty("name").GetString() == "Change Request");
        Assert.Equal("InProgress", States(custom)["Ready for QA"]);
        // The Agile project of the same collection keeps its own process.
        Assert.Contains(Values(await GetJsonAsync(Types)), type => type.GetProperty("name").GetString() == "User Story");
    }

    [Fact]
    public async Task The_states_of_one_type_come_in_an_envelope_with_name_color_and_category()
    {
        var envelope = await GetJsonAsync("/DefaultCollection/Platform/_apis/wit/workitemtypes/Bug/states?api-version=7.0");
        var states = Values(envelope);

        Assert.Equal(states.Length, envelope.GetProperty("count").GetInt32());
        Assert.Equal(["New", "Active", "Resolved", "Closed"], states.Select(state => state.GetProperty("name").GetString()));
        Assert.Equal(["Proposed", "InProgress", "Resolved", "Completed"], states.Select(state => state.GetProperty("category").GetString()));
        Assert.All(states, state => Assert.Matches("^[0-9a-fA-F]{6}$", state.GetProperty("color").GetString()));
    }

    [Fact]
    public async Task Type_names_match_case_insensitively_and_may_contain_spaces()
    {
        var states = Values(await GetJsonAsync("/DefaultCollection/Platform/_apis/wit/workitemtypes/user%20story/states?api-version=7.0"));

        Assert.Equal(5, states.Length);
    }

    [Theory]
    [InlineData("/DefaultCollection/Platform/_apis/wit/workitemtypes/No%20Such%20Type/states?api-version=7.0")]
    [InlineData("/DefaultCollection/NoSuchProject/_apis/wit/workitemtypes?api-version=7.0")]
    [InlineData("/DefaultCollection/NoSuchProject/_apis/wit/workitemtypes/Bug/states?api-version=7.0")]
    public async Task An_unknown_type_or_project_is_404(string url)
    {
        using var response = await GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Work_items_of_a_scrum_project_use_only_its_types_and_states()
    {
        LoadWithScrumPayments();
        Engine.Advance(TimeSpan.FromHours(6));

        var payments = Store.Items.Where(item => item.ProjectName == "Payments").ToList();
        var platform = Store.Items.Where(item => item.ProjectName == "Platform").ToList();

        Assert.NotEmpty(payments);
        Assert.All(payments, item =>
        {
            var type = WorkItemProcess.ScrumCustom.Single(candidate => candidate.Name == item.Type);
            Assert.Contains(item.State, type.Categories.Keys);
        });
        Assert.Contains(payments, item => item.Type == "Change Request");
        Assert.Contains(payments, item => item.Type == "Product Backlog Item");
        Assert.All(platform, item => Assert.Contains(WorkItemProcess.Agile, type => type.Name == item.Type));
    }

    [Theory]
    [InlineData("""{ "Payments": "waterfall" }""", "processes.Payments")]
    [InlineData("""{ "Nowhere": "scrumCustom" }""", "processes.Nowhere")]
    public void A_process_must_be_known_and_name_a_project_of_the_collection(string processes, string field)
    {
        var json = TestScenarios.With(node => node["collections"]![0]!["workItems"]!["processes"] = JsonNode.Parse(processes));

        var error = Assert.Throws<ScenarioValidationException>(() => ScenarioLoader.Parse(json));

        Assert.Contains(error.Errors, message => message.Contains(field, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        LoadWithScrumPayments();
        var types = Values(await GetJsonAsync(ScrumTypes));
        var states = Values(await GetJsonAsync("/DefaultCollection/Payments/_apis/wit/workitemtypes/Change%20Request/states?api-version=7.0"));
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["WorkItemType"] = [.. types],
            ["WorkItemIcon"] = [.. types.Select(type => type.GetProperty("icon"))],
            ["WorkItemStateColor"] = [.. states, .. types.SelectMany(type => type.GetProperty("states").EnumerateArray())],
        };

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => _checker.Check(item, sample.Key))).ToList();
        var emitted = samples.SelectMany(sample => sample.Value.SelectMany(item => item.EnumerateObject().Select(property => $"{sample.Key}.{property.Name}"))).ToHashSet();
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];
        var unlisted = samples.Keys
            .SelectMany(definition => _checker.PropertiesOf(definition).Select(property => $"{definition}.{property}"))
            .Where(field => !emitted.Contains(field) && !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
        Assert.Empty(unlisted);
    }
}
