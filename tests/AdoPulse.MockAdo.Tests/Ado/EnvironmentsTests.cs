using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-067: Environments - List and Environment Deployment Records - List (api-version 7.0): each project's Dev, Test,
/// and Production environments, and deployments made from the seed, newest first, paged with continuationToken and top.
/// </summary>
[Trait("Category", "Integration")]
public sealed class EnvironmentsTests : WorkItemApiTestBase
{
    private const string Environments = "/DefaultCollection/Platform/_apis/distributedtask/environments";
    private static readonly string[] _results = ["succeeded", "succeededWithIssues", "failed", "canceled", "skipped"];
    private static readonly string[] _definitions = ["EnvironmentInstance", "EnvironmentDeploymentExecutionRecord"];

    private async Task<JsonElement[]> EnvironmentsAsync(string path = Environments) => Values(await GetJsonAsync(path));

    private async Task<JsonElement[]> RecordsAsync(int environment, string query = "?top=10000") =>
        Values(await GetJsonAsync($"{Environments}/{environment}/environmentdeploymentrecords{query}"));

    private async Task<int> IdOfAsync(string name) =>
        (await EnvironmentsAsync()).Single(environment => environment.GetProperty("name").GetString() == name).GetProperty("id").GetInt32();

    [Fact]
    public async Task Each_project_has_dev_test_and_production_environments_with_ids_of_their_own()
    {
        var platform = await EnvironmentsAsync();
        var payments = await EnvironmentsAsync("/DefaultCollection/Payments/_apis/distributedtask/environments");

        Assert.Equal(["Dev", "Test", "Production"], platform.Select(environment => environment.GetProperty("name").GetString()));
        Assert.Equal("Platform", platform[0].GetProperty("project").GetProperty("name").GetString());
        Assert.Empty(platform.Select(environment => environment.GetProperty("id").GetInt32())
            .Intersect(payments.Select(environment => environment.GetProperty("id").GetInt32())));
    }

    [Fact]
    public async Task Records_come_newest_first_with_a_pipeline_stage_result_and_times_in_order()
    {
        var dev = await IdOfAsync("Dev");

        var all = await RecordsAsync(dev);
        var records = all.Where(record => record.TryGetProperty("finishTime", out _)).ToArray();

        Assert.NotEmpty(records);
        var ids = all.Select(record => record.GetProperty("id").GetInt64()).ToList();
        Assert.Equal(ids.OrderByDescending(id => id), ids);
        Assert.All(records, record =>
        {
            Assert.Equal(dev, record.GetProperty("environmentId").GetInt32());
            Assert.Equal("Deploy to Dev", record.GetProperty("stageName").GetString());
            Assert.Contains(record.GetProperty("result").GetString(), _results);
            Assert.False(string.IsNullOrEmpty(record.GetProperty("definition").GetProperty("name").GetString()));
            var queued = record.GetProperty("queueTime").GetDateTimeOffset();
            var started = record.GetProperty("startTime").GetDateTimeOffset();
            var finished = record.GetProperty("finishTime").GetDateTimeOffset();
            Assert.True(queued <= started && started <= finished && finished <= Engine.Current.Now);
        });
    }

    [Fact]
    public async Task Dev_deploys_most_often_then_test_then_production()
    {
        var week = Engine.Current.Now.AddDays(-7);
        async Task<int> CountAsync(string name) =>
            (await RecordsAsync(await IdOfAsync(name))).Count(record => record.TryGetProperty("finishTime", out var finished) && finished.GetDateTimeOffset() >= week);

        var (dev, test, production) = (await CountAsync("Dev"), await CountAsync("Test"), await CountAsync("Production"));

        Assert.True(dev > test && test > production && production > 0, $"Dev {dev}, Test {test}, Production {production}");
    }

    [Fact]
    public async Task Records_page_with_top_and_a_continuation_token()
    {
        var dev = await IdOfAsync("Dev");
        var all = await RecordsAsync(dev);

        using var first = await GetAsync($"{Environments}/{dev}/environmentdeploymentrecords?top=5");
        var token = first.Headers.GetValues("x-ms-continuationtoken").Single();
        var second = await RecordsAsync(dev, $"?top=5&continuationToken={Uri.EscapeDataString(token)}");

        Assert.Equal(5, Values(JsonDocument.Parse(await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement).Length);
        Assert.Equal(all.Skip(5).Take(5).Select(record => record.GetProperty("id").GetInt64()), second.Select(record => record.GetProperty("id").GetInt64()));
    }

    [Fact]
    public async Task A_deployment_not_finished_is_listed_first_without_a_result_or_finish_time_and_without_a_start_while_it_waits()
    {
        var environments = await EnvironmentsAsync();
        var (running, waiting) = (false, false);
        for (var step = 0; step < 24 * 12 && !(running && waiting); step++)
        {
            foreach (var environment in environments)
            {
                var records = await RecordsAsync(environment.GetProperty("id").GetInt32(), "?top=5");
                var unfinished = records.TakeWhile(record => !record.TryGetProperty("finishTime", out _)).ToList();
                Assert.All(records.Skip(unfinished.Count), record => Assert.True(record.TryGetProperty("finishTime", out _)));
                foreach (var record in unfinished)
                {
                    Assert.False(record.TryGetProperty("result", out _));
                    Assert.True(record.GetProperty("queueTime").GetDateTimeOffset() <= Engine.Current.Now);
                    if (record.TryGetProperty("startTime", out _))
                    {
                        running = true;
                    }
                    else
                    {
                        waiting = true;
                    }
                }
            }
            Engine.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.True(running, "No running deployment was listed.");
        Assert.True(waiting, "No waiting deployment was listed.");
    }

    [Fact]
    public async Task An_unknown_environment_is_ado_404()
    {
        using var response = await GetAsync($"{Environments}/999999/environmentdeploymentrecords");

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("PlaceholderEnvironmentNotFound", body.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task The_scenario_names_the_environments_and_an_empty_list_has_none()
    {
        LoadScenario(json => json["collections"]![0]!["environments"] = System.Text.Json.Nodes.JsonNode.Parse("[\"QA\",\"Live\"]"));
        Assert.Equal(["QA", "Live"], (await EnvironmentsAsync()).Select(environment => environment.GetProperty("name").GetString()));

        LoadScenario(json => json["collections"]![0]!["environments"] = new System.Text.Json.Nodes.JsonArray());
        Assert.Empty(await EnvironmentsAsync());

        Assert.ThrowsAny<Exception>(() => LoadScenario(json => json["collections"]![0]!["environments"] = System.Text.Json.Nodes.JsonNode.Parse("[\" \"]")));
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var environments = await EnvironmentsAsync();
        var records = (await RecordsAsync(await IdOfAsync("Production"))).Take(50).ToList();
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["EnvironmentInstance"] = [.. environments],
            ["EnvironmentDeploymentExecutionRecord"] = records,
            ["TaskOrchestrationOwner"] = [.. records.Select(record => record.GetProperty("definition")), .. records.Select(record => record.GetProperty("owner"))],
            ["IdentityRef"] = [.. environments.Select(environment => environment.GetProperty("createdBy"))],
        };

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => checker.Check(item, sample.Key))).ToList();
        var emitted = samples.SelectMany(sample => sample.Value.SelectMany(item => item.EnumerateObject().Select(property => $"{sample.Key}.{property.Name}"))).ToHashSet();
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];
        var unlisted = _definitions
            .SelectMany(definition => checker.PropertiesOf(definition).Select(property => $"{definition}.{property}"))
            .Where(field => !emitted.Contains(field) && !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
        Assert.Empty(unlisted);
    }
}
