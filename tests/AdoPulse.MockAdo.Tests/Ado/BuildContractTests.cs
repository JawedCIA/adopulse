using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>Build, definition, and timeline responses match their Learn 7.0 definitions; every field left out is a listed open question.</summary>
[Trait("Category", "Integration")]
public sealed class BuildContractTests : AdoApiTestBase
{
    private const string Project = "/DefaultCollection/Platform/_apis";

    private static readonly string[] _definitions =
    [
        "Build", "DefinitionReference", "BuildDefinitionReference", "AgentPoolQueue", "TaskAgentPoolReference",
        "TaskOrchestrationPlanReference", "Timeline", "TimelineRecord", "Issue", "TaskReference",
    ];

    private static readonly Dictionary<string, string> _nested = new()
    {
        ["Build.definition"] = "DefinitionReference",
        ["Build.queue"] = "AgentPoolQueue",
        ["Build.orchestrationPlan"] = "TaskOrchestrationPlanReference",
        ["Build.plans"] = "TaskOrchestrationPlanReference",
        ["BuildDefinitionReference.queue"] = "AgentPoolQueue",
        ["AgentPoolQueue.pool"] = "TaskAgentPoolReference",
        ["Timeline.records"] = "TimelineRecord",
        ["TimelineRecord.issues"] = "Issue",
        ["TimelineRecord.task"] = "TaskReference",
    };

    private readonly ContractChecker _checker = new();

    private async Task<Dictionary<string, List<JsonElement>>> SampleResponsesAsync()
    {
        LoadScenario(scenario =>
        {
            var collection = scenario["collections"]![0]!;
            collection["buildsPerHour"] = 120;
            collection["historicalBuilds"] = 300;
            scenario["pools"]![0]!["agents"] = 2;
            scenario["pools"]![1]!["agents"] = 2;
        });
        Engine.Advance(TimeSpan.FromHours(2));

        var builds = Values(await GetJsonAsync($"{Project}/build/builds?$top=5000"));
        var timelines = new List<JsonElement>();
        foreach (var status in new[] { "notStarted", "inProgress", "completed" })
        {
            var build = builds.First(candidate => candidate.GetProperty("status").GetString() == status);
            timelines.Add(await GetJsonAsync($"{Project}/build/builds/{build.GetProperty("id").GetInt32()}/timeline"));
        }
        foreach (var result in new[] { "failed", "partiallySucceeded", "canceled" })
        {
            var build = builds.First(candidate => candidate.TryGetProperty("result", out var value) && value.GetString() == result);
            timelines.Add(await GetJsonAsync($"{Project}/build/builds/{build.GetProperty("id").GetInt32()}/timeline"));
        }

        return new()
        {
            ["Build"] = [.. builds],
            ["BuildDefinitionReference"] = [.. Values(await GetJsonAsync($"{Project}/build/definitions"))],
            ["Timeline"] = timelines,
        };
    }

    [Fact]
    public async Task Build_responses_match_the_learn_definitions()
    {
        var samples = await SampleResponsesAsync();

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => _checker.Check(item, sample.Key))).ToList();

        Assert.All(samples, sample => Assert.NotEmpty(sample.Value));
        Assert.Empty(violations);
    }

    [Fact]
    public async Task Build_fields_the_mock_leaves_out_are_listed_as_open_questions()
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

        Assert.Contains("TimelineRecord.result", emitted);
        Assert.Contains("Issue.message", emitted);
        Assert.Contains("TaskReference.version", emitted);
        Assert.Empty(unlisted);
    }

    private static HashSet<string> Emitted(Dictionary<string, List<JsonElement>> samples)
    {
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        void Visit(JsonElement item, string definition)
        {
            foreach (var property in item.EnumerateObject())
            {
                var field = $"{definition}.{property.Name}";
                emitted.Add(field);
                if (!_nested.TryGetValue(field, out var child))
                {
                    continue;
                }
                var children = property.Value.ValueKind == JsonValueKind.Array ? [.. property.Value.EnumerateArray()] : new[] { property.Value };
                foreach (var value in children.Where(value => value.ValueKind == JsonValueKind.Object))
                {
                    Visit(value, child);
                }
            }
        }
        foreach (var (definition, items) in samples)
        {
            items.ForEach(item => Visit(item, definition));
        }
        return emitted;
    }
}
