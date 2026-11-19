using System.Globalization;
using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-042: Test Runs - Query and Runs - List (api-version 7.0), test runs published by the completed builds of
/// test-running pipelines, and Analytics TestResultsDaily for flaky tests (OData v3.0-preview and v4.0-preview).
/// </summary>
[Trait("Category", "Integration")]
public sealed class TestRunsTests : WorkItemApiTestBase
{
    private const string Runs = "/DefaultCollection/Platform/_apis/test/runs";

    private static string IsoParameter(DateTimeOffset at) => Uri.EscapeDataString(at.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));

    private DateTimeOffset Now => Engine.Current.Now;

    private string Window(int days = 7, int endDaysAgo = 0) =>
        $"{Runs}?minLastUpdatedDate={IsoParameter(Now.AddDays(-endDaysAgo - days))}&maxLastUpdatedDate={IsoParameter(Now.AddDays(-endDaysAgo))}";

    private async Task<(JsonElement[] Runs, string? Next)> QueryAsync(string url)
    {
        using var response = await GetAsync(url);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        var next = response.Headers.TryGetValues("x-ms-continuationtoken", out var values) ? values.Single() : null;
        return (Values(JsonDocument.Parse(text).RootElement), next);
    }

    private async Task<List<JsonElement>> AllAsync(string url)
    {
        var all = new List<JsonElement>();
        string? token = null;
        do
        {
            var (page, next) = await QueryAsync(token is null ? url : $"{url}&continuationToken={Uri.EscapeDataString(token)}");
            all.AddRange(page);
            token = next;
        }
        while (token is not null);
        return all;
    }

    private BuildState Build(JsonElement run) =>
        Engine.Current.Collections[0].CompletedBuilds[int.Parse(run.GetProperty("build").GetProperty("id").GetString()!, CultureInfo.InvariantCulture)];

    [Fact]
    public async Task Completed_builds_of_test_running_pipelines_publish_one_automated_run_each()
    {
        var runs = await AllAsync(Window());

        Assert.NotEmpty(runs);
        Assert.All(runs, run =>
        {
            var build = Build(run);
            Assert.True(TestRunCatalog.RunsTests(build.DefinitionName), build.DefinitionName);
            Assert.Equal(build.FinishTime, run.GetProperty("completedDate").GetDateTimeOffset());
            Assert.Equal("Completed", run.GetProperty("state").GetString());
            Assert.True(run.GetProperty("isAutomated").GetBoolean());
            Assert.Equal(build.DefinitionId, run.GetProperty("pipelineReference").GetProperty("pipelineId").GetInt32());
            var total = run.GetProperty("totalTests").GetInt32();
            Assert.Equal(total, run.GetProperty("passedTests").GetInt32() + run.GetProperty("unanalyzedTests").GetInt32()
                + run.GetProperty("notApplicableTests").GetInt32() + run.GetProperty("incompleteTests").GetInt32());
            Assert.InRange(total, 30, 90);
        });
        Assert.Equal(runs.Count, runs.Select(run => run.GetProperty("id").GetInt32()).Distinct().Count());
        // Builds that never reached their Test task (canceled, abandoned, or failed earlier) publish no run.
        var published = runs.Select(run => Build(run).Id).ToHashSet();
        var testRunning = Engine.Current.Collections[0].CompletedBuilds.Values
            .Where(build => TestRunCatalog.RunsTests(build.DefinitionName) && build.FinishTime >= Now.AddDays(-7))
            .ToList();
        Assert.Contains(testRunning, build => !published.Contains(build.Id));
        Assert.All(testRunning.Where(build => published.Contains(build.Id)), build => Assert.NotNull(TestRunCatalog.For(Engine.Current.Collections[0], build)));
    }

    [Fact]
    public async Task A_build_that_failed_before_its_test_task_publishes_no_run()
    {
        var runs = await AllAsync(Window());
        var published = runs.Select(run => Build(run).Id).ToHashSet();
        var collection = Engine.Current.Collections[0];
        var failedEarly = collection.CompletedBuilds.Values
            .Where(build => TestRunCatalog.RunsTests(build.DefinitionName) && build.FinishTime >= Now.AddDays(-7)
                && build.Outcome == JobOutcome.Failed
                && BuildTimeline.Records(build, Now).Any(record => record.Type == BuildTimeline.TaskType
                    && record.Result == TimelineResult.Failed && BuildTimeline.TaskNames.IndexOf(record.Name) < BuildTimeline.TestTask))
            .ToList();

        Assert.NotEmpty(failedEarly);
        Assert.All(failedEarly, build => Assert.DoesNotContain(build.Id, published));
    }

    [Fact]
    public async Task A_build_that_failed_in_its_tests_has_failures_and_the_same_run_reads_the_same_twice()
    {
        var first = await AllAsync(Window());
        var second = await AllAsync(Window());

        Assert.Equal(first.Select(run => run.GetRawText()), second.Select(run => run.GetRawText()));
        Assert.Contains(first, run => run.GetProperty("unanalyzedTests").GetInt32() > 0);
        Assert.Contains(first, run => run.GetProperty("unanalyzedTests").GetInt32() == 0);
    }

    [Fact]
    public async Task Pages_hold_at_most_top_runs_and_continue_without_overlap()
    {
        var all = await AllAsync(Window());
        var (page, next) = await QueryAsync(Window() + "&$top=5");

        Assert.Equal(5, page.Length);
        Assert.NotNull(next);
        var paged = await AllAsync(Window() + "&$top=5");
        Assert.Equal(all.Select(run => run.GetProperty("id").GetInt32()), paged.Select(run => run.GetProperty("id").GetInt32()));
    }

    [Theory]
    [InlineData("?minLastUpdatedDate=2026-11-01T00:00:00Z")]
    [InlineData("?maxLastUpdatedDate=2026-11-01T00:00:00Z")]
    [InlineData("?minLastUpdatedDate=2026-11-01T00:00:00Z&maxLastUpdatedDate=2026-11-09T00:00:00Z")]
    [InlineData("?minLastUpdatedDate=2026-11-01T00:00:00Z&maxLastUpdatedDate=2026-11-02T00:00:00Z&$top=101")]
    [InlineData("?minLastUpdatedDate=yesterday&maxLastUpdatedDate=2026-11-02T00:00:00Z")]
    public async Task A_query_needs_both_dates_at_most_seven_days_apart_and_top_at_most_100(string query)
    {
        using var response = await GetAsync(Runs + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Runs_list_answers_the_probes_single_run()
    {
        var runs = Values(await GetJsonAsync(Runs + "?$top=1"));

        Assert.Single(runs);
    }

    [Fact]
    public async Task Runs_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var runs = await AllAsync(Window());
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["TestRun"] = [.. runs],
            ["ShallowReference"] = [.. runs.Select(run => run.GetProperty("build")), .. runs.Select(run => run.GetProperty("project"))],
            ["PipelineReference"] = [.. runs.Select(run => run.GetProperty("pipelineReference"))],
        };

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => checker.Check(item, sample.Key))).ToList();
        var emitted = samples.SelectMany(sample => sample.Value.SelectMany(item => item.EnumerateObject().Select(property => $"{sample.Key}.{property.Name}"))).ToHashSet();
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];
        var unlisted = samples.Keys
            .SelectMany(definition => checker.PropertiesOf(definition).Select(property => $"{definition}.{property}"))
            .Where(field => !emitted.Contains(field) && !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
        Assert.Empty(unlisted);
    }

    // Analytics TestResultsDaily (OData).

    private static string Flaky(string version, string sinceDateSk) =>
        $"/DefaultCollection/Platform/_odata/{version}/TestResultsDaily?$apply=" + Uri.EscapeDataString(TestRunCatalog.FlakyApply(sinceDateSk));

    private async Task<HttpResponseMessage> ODataGetAsync(string url)
    {
        using var client = Factory.CreateAuthenticatedClient();
        return await client.GetAsync(url, TestContext.Current.CancellationToken);
    }

    private string SinceDateSk(int days) => Now.AddDays(-days).UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    [Theory]
    [InlineData("v4.0-preview")]
    [InlineData("v3.0-preview")]
    public async Task Flaky_tests_are_tests_that_both_passed_and_failed_on_a_pipeline_in_the_window(string version)
    {
        using var response = await ODataGetAsync(Flaky(version, SinceDateSk(7)));
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {text}");
        var rows = JsonDocument.Parse(text).RootElement.GetProperty("value").EnumerateArray().ToList();

        Assert.NotEmpty(rows);
        var checker = new ContractChecker();
        Assert.Empty(rows.SelectMany(row => checker.Check(row, "AnalyticsTestResultsDailyFlaky")));
        Assert.All(rows, row =>
        {
            Assert.True(row.GetProperty("ResultPassCount").GetInt32() > 0);
            Assert.True(row.GetProperty("ResultFailCount").GetInt32() > 0);
            Assert.Equal(row.GetProperty("ResultCount").GetInt32(),
                row.GetProperty("ResultPassCount").GetInt32() + row.GetProperty("ResultFailCount").GetInt32());
            Assert.Equal(0, row.GetProperty("ResultFlakyCount").GetInt32());
            Assert.True(TestRunCatalog.RunsTests(row.GetProperty("Pipeline").GetProperty("PipelineName").GetString()!));
        });
        // The deliberately flaky tests are among them; steady tests that failed only in a broken build may be too.
        var names = rows.Select(row => row.GetProperty("Test").GetProperty("TestName").GetString()).ToHashSet();
        Assert.Contains(names, name => name!.Contains("Flaky", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("v2.0")]
    [InlineData("v1.0")]
    public async Task Released_versions_have_no_test_entities(string version)
    {
        using var response = await ODataGetAsync(Flaky(version, SinceDateSk(7)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"error\"", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("$apply=aggregate(ResultCount with sum as ResultCount)")]
    [InlineData("$apply=filter(Workflow eq 'Build' and DateSK ge 2026111)/groupby((Pipeline/PipelineName), aggregate(ResultCount with sum as ResultCount))")]
    public async Task Other_queries_are_a_400_odata_error(string query)
    {
        using var response = await ODataGetAsync($"/DefaultCollection/Platform/_odata/v4.0-preview/TestResultsDaily?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task With_analytics_turned_off_the_entity_answers_404()
    {
        LoadScenario(json => json["collections"]![0]!["analytics"] = false);

        using var response = await ODataGetAsync(Flaky("v4.0-preview", SinceDateSk(7)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void A_flaky_pipeline_has_three_flaky_tests_in_a_fixed_catalogue()
    {
        var collection = Engine.Current.Collections[0];
        var definition = collection.Definitions.First(candidate => TestRunCatalog.RunsTests(candidate.Name));

        var catalogue = TestRunCatalog.Catalogue(definition);

        Assert.InRange(catalogue.Count, 30, 90);
        Assert.Equal(3, catalogue.Count(test => test.Flaky));
        Assert.Equal(catalogue, TestRunCatalog.Catalogue(definition));
        Assert.False(TestRunCatalog.RunsTests("Platform Docs"));
        Assert.True(TestRunCatalog.RunsTests("Platform CI 2"));
    }
}
