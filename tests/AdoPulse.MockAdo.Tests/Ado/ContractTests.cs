using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>Every mock response object matches its Learn 7.0 definition; every field the mock leaves out is a listed open question.</summary>
[Trait("Category", "Integration")]
public sealed class ContractTests : AdoApiTestBase
{
    private static readonly string[] _definitions =
        ["TeamProjectReference", "TaskAgentPool", "TaskAgent", "TaskAgentJobRequest", "TaskAgentReference", "TaskOrchestrationOwner"];

    private readonly ContractChecker _checker = new();

    private async Task<Dictionary<string, List<JsonElement>>> SampleResponsesAsync()
    {
        LoadScenario(s => s["collections"]![0]!["buildsPerHour"] = 600);
        Engine.Advance(TimeSpan.FromMinutes(45));
        var pool = Engine.Current.Collections[0].Pools[0];

        var agents = Values(await GetJsonAsync(
            $"{Collection}/distributedtask/pools/{pool.Id}/agents?includeAssignedRequest=true&includeLastCompletedRequest=true&includeCapabilities=true"));
        return new()
        {
            ["TeamProjectReference"] = [.. Values(await GetJsonAsync($"{Collection}/projects"))],
            ["TaskAgentPool"] = [.. Values(await GetJsonAsync($"{Collection}/distributedtask/pools"))],
            ["TaskAgent"] = [.. agents],
            ["TaskAgentJobRequest"] = [.. Values(await GetJsonAsync($"{Collection}/distributedtask/pools/{pool.Id}/jobrequests"))],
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
            ["assignedRequest"] = "TaskAgentJobRequest",
            ["lastCompletedRequest"] = "TaskAgentJobRequest",
            ["reservedAgent"] = "TaskAgentReference",
            ["definition"] = "TaskOrchestrationOwner",
            ["owner"] = "TaskOrchestrationOwner",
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
        return emitted;
    }
}
