using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Protocol;
using AdoPulse.MockAdo.Rest;
using AdoPulse.MockAdo.Routes;
using AdoPulse.MockAdo.Simulation;

namespace AdoPulse.MockAdo.Tests.Ado;

[Trait("Category", "Integration")]
public sealed class BuildsTests : AdoApiTestBase
{
    private const string Project = "/DefaultCollection/Platform/_apis";
    private const string Builds = $"{Project}/build/builds";

    private ProjectState Platform => Engine.Current.Collections[0].Projects.Single(project => project.Name == "Platform");

    /// <summary>A busy test world with history, completed, running, and queued builds.</summary>
    private void LoadBusyWorld(int agents = 2)
    {
        LoadScenario(scenario =>
        {
            var collection = scenario["collections"]![0]!;
            collection["buildsPerHour"] = 120;
            collection["historicalBuilds"] = 200;
            scenario["pools"]![0]!["agents"] = agents;
            scenario["pools"]![1]!["agents"] = agents;
        });
        Engine.Advance(TimeSpan.FromHours(3));
    }

    private List<BuildState> ProjectBuilds() =>
        [.. BuildCatalog.All(Engine.Current.Collections[0], Engine.Current.Pools).Where(build => build.ProjectId == Platform.Id)];

    /// <summary>Follows continuation tokens from <paramref name="token"/> (or the first page) to the last page.</summary>
    private async Task<List<JsonElement>> AllPagesAsync(string url, string? token = null)
    {
        const int MaxPages = 1000;
        var items = new List<JsonElement>();
        var separator = url.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        for (var page = 0; page < MaxPages; page++)
        {
            using var response = await GetAsync(token is null ? url : $"{url}{separator}continuationToken={token}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement.Clone();
            items.AddRange(Values(body));
            token = response.Headers.TryGetValues(ListResult.ContinuationHeader, out var values) ? values.Single() : null;
            if (token is null)
            {
                return items;
            }
        }
        throw new InvalidOperationException($"Paging did not end within {MaxPages} pages.");
    }

    private static int[] Ids(IEnumerable<JsonElement> builds) => [.. builds.Select(build => build.GetProperty("id").GetInt32())];

    private static string Iso(DateTimeOffset time) => Uri.EscapeDataString(time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));

    [Fact]
    public async Task Definitions_list_the_project_definitions_with_their_queue()
    {
        LoadScenario();
        var collection = Engine.Current.Collections[0];

        var definitions = Values(await GetJsonAsync($"{Project}/build/definitions"));

        var expected = collection.Definitions.Where(definition => definition.ProjectId == Platform.Id).ToList();
        Assert.Equal(expected.Select(definition => definition.Id), definitions.Select(d => d.GetProperty("id").GetInt32()));
        Assert.Equal(expected.Select(definition => definition.Name), definitions.Select(d => d.GetProperty("name").GetString()));
        Assert.All(definitions.Zip(expected), pair =>
        {
            var (json, definition) = pair;
            var pool = Engine.Current.Pools.Single(candidate => candidate.Id == definition.PoolId);
            Assert.Equal(pool.Id, json.GetProperty("queue").GetProperty("pool").GetProperty("id").GetInt32());
            Assert.Equal(pool.Name, json.GetProperty("queue").GetProperty("name").GetString());
            Assert.Equal(Platform.Id, json.GetProperty("project").GetProperty("id").GetGuid());
            Assert.Equal("build", json.GetProperty("type").GetString());
            Assert.Equal("enabled", json.GetProperty("queueStatus").GetString());
        });
    }

    [Fact]
    public async Task Definitions_honor_ids_name_order_and_paging()
    {
        LoadScenario();
        var ids = Engine.Current.Collections[0].Definitions.Where(d => d.ProjectId == Platform.Id).Select(d => d.Id).ToList();

        var byId = Values(await GetJsonAsync($"{Project}/build/definitions?definitionIds={ids[2]},{ids[0]}"));
        var byName = Values(await GetJsonAsync($"{Project}/build/definitions?name=platform%20r*"));
        var descending = Values(await GetJsonAsync($"{Project}/build/definitions?queryOrder=definitionNameDescending"));
        var paged = await AllPagesAsync($"{Project}/build/definitions?$top=2");

        Assert.Equal([ids[0], ids[2]], Ids(byId));
        Assert.Equal(["Platform Release"], byName.Select(d => d.GetProperty("name").GetString()));
        Assert.Equal(["Platform Release", "Platform Nightly", "Platform CI"], descending.Select(d => d.GetProperty("name").GetString()));
        Assert.Equal(ids, Ids(paged));
    }

    [Fact]
    public async Task Builds_match_the_simulated_builds_and_their_job_requests()
    {
        LoadBusyWorld();
        var requests = new Dictionary<int, JsonElement>();
        foreach (var pool in Engine.Current.Pools)
        {
            foreach (var request in Values(await GetJsonAsync($"{Collection}/distributedtask/pools/{pool.Id}/jobrequests")))
            {
                requests[request.GetProperty("owner").GetProperty("id").GetInt32()] = request;
            }
        }

        var builds = await AllPagesAsync(Builds);

        Assert.Equal(ProjectBuilds().Select(build => build.Id).Order(), Ids(builds).Order());
        var matched = builds.Where(build => requests.ContainsKey(build.GetProperty("id").GetInt32())).ToList();
        Assert.Contains(matched, build => build.GetProperty("status").GetString() == "notStarted");
        Assert.Contains(matched, build => build.GetProperty("status").GetString() == "inProgress");
        Assert.Contains(matched, build => build.GetProperty("status").GetString() == "completed");
        Assert.All(matched, build =>
        {
            var request = requests[build.GetProperty("id").GetInt32()];
            Assert.Equal(request.GetProperty("owner").GetProperty("name").GetString(), build.GetProperty("buildNumber").GetString());
            Assert.Equal(request.GetProperty("definition").GetProperty("id").GetInt32(), build.GetProperty("definition").GetProperty("id").GetInt32());
            Assert.Equal(request.GetProperty("definition").GetProperty("name").GetString(), build.GetProperty("definition").GetProperty("name").GetString());
            Assert.Equal(request.GetProperty("scopeId").GetGuid(), build.GetProperty("project").GetProperty("id").GetGuid());
            Assert.Equal(request.GetProperty("planId").GetGuid(), build.GetProperty("orchestrationPlan").GetProperty("planId").GetGuid());
            Assert.Equal(request.GetProperty("poolId").GetInt32(), build.GetProperty("queue").GetProperty("pool").GetProperty("id").GetInt32());
            Assert.Equal(Text(request, "queueTime"), Text(build, "queueTime"));
            Assert.Equal(Text(request, "assignTime"), Text(build, "startTime"));
            Assert.Equal(Text(request, "finishTime"), Text(build, "finishTime"));
            var expected = Text(request, "result") switch
            {
                "succeededWithIssues" => "partiallySucceeded",
                "abandoned" => "failed",
                var other => other,
            };
            Assert.Equal(expected, Text(build, "result"));
        });
    }

    [Fact]
    public async Task Nullable_fields_are_omitted_until_the_build_reaches_them()
    {
        LoadBusyWorld();

        var builds = await AllPagesAsync(Builds);

        foreach (var (status, start, finish, result) in new[]
        {
            ("notStarted", false, false, false),
            ("inProgress", true, false, false),
            ("completed", true, true, true),
        })
        {
            var some = builds.Where(build => build.GetProperty("status").GetString() == status).ToList();
            Assert.NotEmpty(some);
            Assert.All(some, build =>
            {
                Assert.Equal(start, build.TryGetProperty("startTime", out _));
                Assert.Equal(finish, build.TryGetProperty("finishTime", out _));
                Assert.Equal(result, build.TryGetProperty("result", out _));
                Assert.True(build.TryGetProperty("queueTime", out _));
            });
        }
    }

    [Theory]
    [InlineData("statusFilter=notStarted", "notStarted", null)]
    [InlineData("statusFilter=inProgress", "inProgress", null)]
    [InlineData("statusFilter=completed", "completed", null)]
    [InlineData("resultFilter=failed", "completed", "failed")]
    [InlineData("resultFilter=succeeded", "completed", "succeeded")]
    [InlineData("statusFilter=completed&resultFilter=partiallySucceeded", "completed", "partiallySucceeded")]
    public async Task Status_and_result_filters_select_builds(string filter, string status, string? result)
    {
        LoadBusyWorld();
        var expected = ProjectBuilds()
            .Where(build => BuildMapper.Status(build.Status) == status && (result is null || BuildMapper.ResultName(build) == result))
            .Select(build => build.Id).Order().ToList();

        var builds = await AllPagesAsync($"{Builds}?{filter}");

        Assert.NotEmpty(expected);
        Assert.Equal(expected, Ids(builds).Order());
    }

    [Theory]
    [InlineData("statusFilter=all", true)]
    [InlineData("statusFilter=cancelling", false)]
    [InlineData("statusFilter=postponed", false)]
    [InlineData("resultFilter=none", false)]
    public async Task Status_values_the_simulation_never_produces_match_nothing(string filter, bool everything)
    {
        LoadBusyWorld();

        var builds = await AllPagesAsync($"{Builds}?{filter}");

        Assert.Equal(everything ? ProjectBuilds().Count : 0, builds.Count);
    }

    [Fact]
    public async Task Definitions_and_build_ids_filters_select_builds()
    {
        LoadBusyWorld();
        var all = ProjectBuilds();
        var definitions = all.Select(build => build.DefinitionId).Distinct().Order().Take(2).ToList();
        var some = all.Take(3).Select(build => build.Id).ToList();

        var byDefinition = await AllPagesAsync($"{Builds}?definitions={definitions[0]},{definitions[1]}");
        var byId = await AllPagesAsync($"{Builds}?buildIds={string.Join(',', some)}");

        Assert.Equal(all.Where(build => definitions.Contains(build.DefinitionId)).Select(build => build.Id).Order(), Ids(byDefinition).Order());
        Assert.Equal(some.Order(), Ids(byId).Order());
    }

    [Fact]
    public async Task Builds_come_newest_queued_first_unless_query_order_says_otherwise()
    {
        LoadBusyWorld();
        var all = ProjectBuilds();

        var byDefault = Ids(await AllPagesAsync(Builds));
        var queueAscending = Ids(await AllPagesAsync($"{Builds}?queryOrder=queueTimeAscending"));
        var finishDescending = Ids(await AllPagesAsync($"{Builds}?queryOrder=finishTimeDescending"));
        var startAscending = Ids(await AllPagesAsync($"{Builds}?queryOrder=startTimeAscending"));

        Assert.Equal(all.OrderByDescending(b => b.QueueTime).ThenByDescending(b => b.Id).Select(b => b.Id), byDefault);
        Assert.Equal(all.OrderBy(b => b.QueueTime).ThenBy(b => b.Id).Select(b => b.Id), queueAscending);
        Assert.Equal(
            all.Where(b => b.FinishTime is not null).OrderByDescending(b => b.FinishTime).ThenByDescending(b => b.Id)
                .Concat(all.Where(b => b.FinishTime is null).OrderByDescending(b => b.Id)).Select(b => b.Id),
            finishDescending);
        Assert.Equal(
            all.Where(b => b.StartTime is not null).OrderBy(b => b.StartTime).ThenBy(b => b.Id)
                .Concat(all.Where(b => b.StartTime is null).OrderBy(b => b.Id)).Select(b => b.Id),
            startAscending);
    }

    [Fact]
    public async Task Min_and_max_time_filter_on_the_time_the_order_uses()
    {
        LoadBusyWorld();
        var all = ProjectBuilds();
        var now = Engine.Current.Now;
        var (min, max) = (now.AddHours(-2), now.AddHours(-1));

        var queued = await AllPagesAsync($"{Builds}?minTime={Iso(min)}&maxTime={Iso(max)}");
        var finished = await AllPagesAsync($"{Builds}?minTime={Iso(min)}&maxTime={Iso(max)}&queryOrder=finishTimeAscending");
        var sinceMin = await AllPagesAsync($"{Builds}?minTime={Iso(min)}&queryOrder=startTimeDescending");

        Assert.Equal(all.Where(b => b.QueueTime >= min && b.QueueTime < max).Select(b => b.Id).Order(), Ids(queued).Order());
        Assert.Equal(all.Where(b => b.FinishTime >= min && b.FinishTime < max).Select(b => b.Id).Order(), Ids(finished).Order());
        Assert.Equal(all.Where(b => b.StartTime >= min).Select(b => b.Id).Order(), Ids(sinceMin).Order());
        Assert.NotEqual(Ids(queued).Order(), Ids(finished).Order());
    }

    [Fact]
    public async Task Min_time_is_inclusive_and_max_time_exclusive()
    {
        LoadBusyWorld();
        var build = ProjectBuilds().First(candidate => candidate.Status == BuildStatus.Completed);
        var at = Iso(build.QueueTime);

        var fromIt = Ids(await AllPagesAsync($"{Builds}?minTime={at}&maxTime={Iso(build.QueueTime.AddTicks(1))}"));
        var untilIt = Ids(await AllPagesAsync($"{Builds}?minTime={Iso(build.QueueTime.AddTicks(-1))}&maxTime={at}"));

        Assert.Contains(build.Id, fromIt);
        Assert.DoesNotContain(build.Id, untilIt);
    }

    [Fact]
    public async Task Top_and_continuation_page_through_builds_without_repeats_while_builds_arrive()
    {
        LoadBusyWorld();
        var before = ProjectBuilds().OrderByDescending(b => b.QueueTime).ThenByDescending(b => b.Id).Select(b => b.Id).ToList();

        using var first = await GetAsync($"{Builds}?$top=25");
        var firstPage = Ids(Values(JsonDocument.Parse(await first.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement));
        var token = first.Headers.GetValues(ListResult.ContinuationHeader).Single();
        Engine.Advance(TimeSpan.FromMinutes(30));
        var rest = await AllPagesAsync($"{Builds}?$top=25", token);

        Assert.Equal(25, firstPage.Length);
        Assert.Equal(before, [.. firstPage, .. Ids(rest).Where(before.Contains)]);
        Assert.Equal(Ids(rest).Length, Ids(rest).Distinct().Count());
    }

    [Fact]
    public async Task Last_page_has_no_continuation_token()
    {
        LoadBusyWorld();
        var count = ProjectBuilds().Count;

        using var exact = await GetAsync($"{Builds}?$top={count}");
        using var more = await GetAsync($"{Builds}?$top={count - 1}");

        Assert.False(exact.Headers.Contains(ListResult.ContinuationHeader));
        Assert.True(more.Headers.Contains(ListResult.ContinuationHeader));
    }

    [Fact]
    public async Task Get_returns_one_build()
    {
        LoadBusyWorld();
        var build = ProjectBuilds().First(candidate => candidate.Status == BuildStatus.InProgress);

        var json = await GetJsonAsync($"{Builds}/{build.Id}");

        Assert.Equal(build.Id, json.GetProperty("id").GetInt32());
        Assert.Equal("inProgress", json.GetProperty("status").GetString());
        Assert.Equal(build.BuildNumber, json.GetProperty("buildNumber").GetString());
    }

    [Fact]
    public async Task Unknown_non_numeric_or_other_project_build_returns_ado_404()
    {
        LoadBusyWorld();
        var other = BuildCatalog.All(Engine.Current.Collections[0], Engine.Current.Pools).First(build => build.ProjectId != Platform.Id);

        using var unknown = await GetAsync($"{Builds}/999999");
        using var text = await GetAsync($"{Builds}/abc");
        using var elsewhere = await GetAsync($"{Builds}/{other.Id}");
        using var timeline = await GetAsync($"{Builds}/{other.Id}/timeline");

        await AdoErrorAssert.IsAdoErrorAsync(unknown, HttpStatusCode.NotFound);
        await AdoErrorAssert.IsAdoErrorAsync(text, HttpStatusCode.NotFound);
        await AdoErrorAssert.IsAdoErrorAsync(elsewhere, HttpStatusCode.NotFound);
        await AdoErrorAssert.IsAdoErrorAsync(timeline, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Timeline_returns_linked_records_for_the_build()
    {
        LoadBusyWorld();
        var build = ProjectBuilds().First(candidate => candidate.Status == BuildStatus.InProgress);

        var timeline = await GetJsonAsync($"{Builds}/{build.Id}/timeline");
        var byId = await GetJsonAsync($"{Builds}/{build.Id}/timeline/{build.PlanId}");
        using var wrongId = await GetAsync($"{Builds}/{build.Id}/timeline/{Guid.NewGuid()}");

        Assert.Equal(build.PlanId, timeline.GetProperty("id").GetGuid());
        var records = timeline.GetProperty("records").EnumerateArray().ToList();
        var byRecordId = records.ToDictionary(record => record.GetProperty("id").GetGuid());
        var job = Assert.Single(records, record => record.GetProperty("type").GetString() == "Job");
        Assert.Equal(build.JobId, job.GetProperty("id").GetGuid());
        Assert.Equal("inProgress", job.GetProperty("state").GetString());
        Assert.Equal(build.AgentName, job.GetProperty("workerName").GetString());
        Assert.False(job.TryGetProperty("result", out _));
        Assert.All(records.Where(record => record.GetProperty("type").GetString() != "Stage"), record =>
        {
            var parent = byRecordId[record.GetProperty("parentId").GetGuid()];
            var expectedParent = record.GetProperty("type").GetString() switch { "Phase" => "Stage", "Job" => "Phase", _ => "Job" };
            Assert.Equal(expectedParent, parent.GetProperty("type").GetString());
        });
        Assert.False(Assert.Single(records, record => record.GetProperty("type").GetString() == "Stage").TryGetProperty("parentId", out _));
        Assert.Equal(timeline.GetRawText(), byId.GetRawText());
        await AdoErrorAssert.IsAdoErrorAsync(wrongId, HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("statusFilter=running")]
    [InlineData("resultFilter=abandoned")]
    [InlineData("minTime=yesterday")]
    [InlineData("maxTime=2026-13-45")]
    [InlineData("definitions=1,x")]
    [InlineData("buildIds=-3")]
    [InlineData("queryOrder=newestFirst")]
    [InlineData("$top=0")]
    [InlineData("continuationToken=not-a-token")]
    public async Task Invalid_build_parameters_return_ado_400(string query)
    {
        LoadScenario();

        using var response = await GetAsync($"{Builds}?{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("definitionIds=two")]
    [InlineData("queryOrder=random")]
    [InlineData("$top=-1")]
    public async Task Invalid_definition_parameters_return_ado_400(string query)
    {
        LoadScenario();

        using var response = await GetAsync($"{Project}/build/definitions?{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("")]
    [InlineData("$top=5000")]
    [InlineData("$top=2147483647")]
    public async Task A_page_holds_at_most_the_default_page_size(string top)
    {
        LoadScenario(scenario => scenario["collections"]![0]!["historicalBuilds"] = 3000);
        Assert.True(ProjectBuilds().Count > BuildQuery.DefaultPageSize);

        using var response = await GetAsync($"{Builds}?{top}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = Values(JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement);
        Assert.Equal(BuildQuery.DefaultPageSize, page.Length);
        Assert.True(response.Headers.Contains(ListResult.ContinuationHeader));
    }

    [Fact]
    public async Task Build_queries_stay_fast_on_the_large_scenario()
    {
        Engine.Load(ScenarioCatalog.Load("large"));
        Engine.Advance(TimeSpan.FromHours(2));
        var large = "/DefaultCollection/Platform/_apis/build/builds";
        var since = Iso(Engine.Current.Now.AddHours(-6));
        await GetJsonAsync($"{large}?$top=1");
        var timer = Stopwatch.StartNew();

        var firstPage = Values(await GetJsonAsync(large));
        var recentFailures = Values(await GetJsonAsync($"{large}?resultFilter=failed&minTime={since}&queryOrder=finishTimeDescending&$top=200"));
        var running = Values(await GetJsonAsync($"{large}?statusFilter=inProgress"));

        timer.Stop();
        Assert.Equal(BuildQuery.DefaultPageSize, firstPage.Length);
        Assert.NotEmpty(recentFailures);
        Assert.NotEmpty(running);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(5), $"Three queries took {timer.Elapsed.TotalSeconds:F1} s.");
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.GetString() : null;
}
