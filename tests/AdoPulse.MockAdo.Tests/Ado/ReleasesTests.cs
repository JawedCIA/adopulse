using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-067 (classic Release): Definitions - List with $expand=Environments and Deployments - List (api-version 7.0),
/// for every second project, whose release pipeline's stages are the scenario's environments.
/// </summary>
[Trait("Category", "Integration")]
public sealed class ReleasesTests : WorkItemApiTestBase
{
    private const string Payments = "/DefaultCollection/Payments/_apis/release";
    private static readonly string[] _finished = ["succeeded", "partiallySucceeded", "failed"];
    private static readonly string[] _definitions = ["Deployment", "ReleaseDefinition"];
    private static readonly string[] _notDeployed = ["rejected", "queued", "pending", "queuedForAgent"];

    private async Task<JsonElement[]> DeploymentsAsync(string query = "") =>
        Values(await GetJsonAsync($"{Payments}/deployments?$top=100000{query}"));

    [Fact]
    public async Task Every_second_project_has_a_release_pipeline_whose_stages_are_the_scenarios_environments()
    {
        var payments = Values(await GetJsonAsync($"{Payments}/definitions?$expand=Environments"));
        var plain = Values(await GetJsonAsync($"{Payments}/definitions"));
        var platform = Values(await GetJsonAsync("/DefaultCollection/Platform/_apis/release/definitions?$expand=Environments"));

        var definition = Assert.Single(payments);
        Assert.Equal("Payments Release", definition.GetProperty("name").GetString());
        Assert.Equal(["Dev", "Test", "Production"], definition.GetProperty("environments").EnumerateArray().Select(stage => stage.GetProperty("name").GetString()));
        Assert.Equal([1, 2, 3], definition.GetProperty("environments").EnumerateArray().Select(stage => stage.GetProperty("rank").GetInt32()));
        Assert.False(Assert.Single(plain).TryGetProperty("environments", out _));
        Assert.Empty(platform);
    }

    [Fact]
    public async Task Deployments_name_their_pipeline_stage_and_status_with_times_in_order()
    {
        var deployments = await DeploymentsAsync();

        Assert.NotEmpty(deployments);
        Assert.All(deployments, deployment =>
        {
            Assert.Equal("Payments Release", deployment.GetProperty("releaseDefinition").GetProperty("name").GetString());
            var status = deployment.GetProperty("deploymentStatus").GetString();
            if (_finished.Contains(status))
            {
                Assert.True(deployment.GetProperty("queuedOn").GetDateTimeOffset() <= deployment.GetProperty("startedOn").GetDateTimeOffset());
                Assert.True(deployment.GetProperty("startedOn").GetDateTimeOffset() <= deployment.GetProperty("completedOn").GetDateTimeOffset());
                Assert.True(deployment.GetProperty("completedOn").GetDateTimeOffset() <= Engine.Current.Now);
            }
            else if (status == "inProgress")
            {
                Assert.False(deployment.TryGetProperty("completedOn", out _));
                Assert.True(deployment.GetProperty("startedOn").GetDateTimeOffset() <= Engine.Current.Now);
            }
            else
            {
                Assert.Equal("notDeployed", status);
                Assert.Contains(deployment.GetProperty("operationStatus").GetString(), _notDeployed);
                Assert.False(deployment.TryGetProperty("startedOn", out _));
            }
        });
        var week = Engine.Current.Now.AddDays(-7);
        int Count(string stage) => deployments.Count(deployment => deployment.GetProperty("releaseEnvironment").GetProperty("name").GetString() == stage
            && deployment.TryGetProperty("completedOn", out var completed) && completed.GetDateTimeOffset() >= week);
        Assert.True(Count("Dev") > Count("Test") && Count("Test") > Count("Production") && Count("Production") > 0);
        Assert.Contains(deployments, deployment => deployment.GetProperty("deploymentStatus").GetString() == "partiallySucceeded");
        Assert.Contains(deployments, deployment => deployment.GetProperty("deploymentStatus").GetString() == "failed");
    }

    [Fact]
    public async Task Deployments_filter_by_start_time_and_come_in_the_asked_order_up_to_top()
    {
        var all = await DeploymentsAsync("&queryOrder=ascending");
        var started = all.Where(deployment => deployment.TryGetProperty("startedOn", out _)).ToList();
        var from = started[^20].GetProperty("startedOn").GetDateTimeOffset();
        var to = started[^5].GetProperty("startedOn").GetDateTimeOffset();
        string Time(DateTimeOffset time) => Uri.EscapeDataString(time.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));

        var ascending = await DeploymentsAsync($"&queryOrder=ascending&minStartedTime={Time(from)}&maxStartedTime={Time(to)}");
        var descending = Values(await GetJsonAsync($"{Payments}/deployments?queryOrder=descending&$top=3"));
        var starts = ascending.Select(deployment => deployment.GetProperty("startedOn").GetDateTimeOffset()).ToList();

        Assert.Equal(16, ascending.Length);
        Assert.Equal(starts.Order(), starts);
        Assert.Equal((from, to), (starts[0], starts[^1]));
        Assert.Equal(3, descending.Length);
        Assert.True(descending[0].GetProperty("id").GetInt32() > descending[2].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Deployments_filter_by_deployment_status_operation_status_and_modified_time()
    {
        var all = await DeploymentsAsync();
        var since = Engine.Current.Now.AddDays(-1);
        string Time(DateTimeOffset time) => Uri.EscapeDataString(time.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        static string Status(JsonElement deployment) => deployment.GetProperty("deploymentStatus").GetString()!;
        static string Operation(JsonElement deployment) => deployment.GetProperty("operationStatus").GetString()!;
        static DateTimeOffset Modified(JsonElement deployment) => deployment.GetProperty("lastModifiedOn").GetDateTimeOffset();

        var failed = await DeploymentsAsync("&deploymentStatus=Failed");
        var rejected = await DeploymentsAsync($"&deploymentStatus=notDeployed&operationStatus=rejected&minModifiedTime={Time(since)}");
        var everyStatus = await DeploymentsAsync("&deploymentStatus=all&operationStatus=all");

        Assert.Equal(all.Where(deployment => Status(deployment) == "failed").Select(deployment => deployment.GetProperty("id").GetInt32()),
            failed.Select(deployment => deployment.GetProperty("id").GetInt32()));
        Assert.Equal(all.Count(deployment => Status(deployment) == "notDeployed" && Operation(deployment) == "rejected" && Modified(deployment) >= since),
            rejected.Length);
        Assert.All(rejected, deployment => Assert.True(Modified(deployment) >= since));
        Assert.Equal(all.Length, everyStatus.Length);
    }

    [Theory]
    [InlineData("queryOrder=sideways")]
    [InlineData("minStartedTime=yesterday")]
    [InlineData("minModifiedTime=yesterday")]
    [InlineData("deploymentStatus=queued")]
    [InlineData("operationStatus=waiting")]
    [InlineData("$top=0")]
    public async Task Bad_parameters_are_a_placeholder_400(string query)
    {
        using var response = await GetAsync($"{Payments}/deployments?{query}");

        var body = await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("PlaceholderInvalidParameter", body.GetProperty("typeKey").GetString());
    }

    [Fact]
    public async Task No_continuation_token_is_sent_as_learn_does_not_document_one()
    {
        using var response = await GetAsync($"{Payments}/deployments?$top=2");

        Assert.False(response.Headers.Contains("x-ms-continuationtoken"));
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var definitions = Values(await GetJsonAsync($"{Payments}/definitions?$expand=Environments"));
        var deployments = (await DeploymentsAsync()).TakeLast(60).ToList();
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["Deployment"] = deployments,
            ["ReleaseDefinition"] = [.. definitions],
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
