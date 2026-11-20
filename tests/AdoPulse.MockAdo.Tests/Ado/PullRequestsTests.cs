using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-043: Repositories - List and Get Pull Requests By Project (api-version 7.0), pull requests computed from the
/// seed and the simulated time: opened, voted on, then completed or abandoned; some drafts, some with conflicts.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PullRequestsTests : WorkItemApiTestBase
{
    private const string Repositories = "/DefaultCollection/Platform/_apis/git/repositories";
    private const string PullRequests = "/DefaultCollection/Platform/_apis/git/pullrequests";

    private async Task<JsonElement[]> PullRequestsAsync(string query = "") =>
        Values(await GetJsonAsync(PullRequests + query));

    private async Task<List<JsonElement>> AllAsync(string status)
    {
        var all = new List<JsonElement>();
        for (var skip = 0; ; skip += 100)
        {
            var page = await PullRequestsAsync($"?searchCriteria.status={status}&$top=100&$skip={skip}");
            all.AddRange(page);
            if (page.Length < 100)
            {
                return all;
            }
        }
    }

    [Fact]
    public async Task Each_project_has_two_to_four_repositories_with_main_as_the_default_branch()
    {
        var repositories = Values(await GetJsonAsync(Repositories));

        Assert.InRange(repositories.Length, 2, 4);
        Assert.Contains(repositories, repository => repository.GetProperty("name").GetString() == "Platform");
        Assert.All(repositories, repository =>
        {
            Assert.Equal("refs/heads/main", repository.GetProperty("defaultBranch").GetString());
            Assert.Equal("Platform", repository.GetProperty("project").GetProperty("name").GetString());
            Assert.False(repository.GetProperty("isDisabled").GetBoolean());
        });
    }

    [Fact]
    public async Task Active_pull_requests_by_default_newest_first_with_votes_and_no_closed_date()
    {
        var active = await PullRequestsAsync();

        Assert.NotEmpty(active);
        Assert.All(active, pr =>
        {
            Assert.Equal("active", pr.GetProperty("status").GetString());
            Assert.False(pr.TryGetProperty("closedDate", out _));
            Assert.Equal("refs/heads/main", pr.GetProperty("targetRefName").GetString());
            Assert.Equal("Platform", pr.GetProperty("repository").GetProperty("project").GetProperty("name").GetString());
            Assert.All(pr.GetProperty("reviewers").EnumerateArray(), reviewer =>
                Assert.Contains(reviewer.GetProperty("vote").GetInt32(), new[] { 10, 5, 0, -5, -10 }));
        });
        var ids = active.Select(pr => pr.GetProperty("pullRequestId").GetInt32()).ToList();
        Assert.Equal(ids.OrderDescending(), ids);
    }

    [Fact]
    public async Task Closed_pull_requests_have_their_closed_date_after_creation_and_the_mix_includes_drafts_and_conflicts()
    {
        var completed = await AllAsync("completed");
        var abandoned = await AllAsync("abandoned");
        var active = await AllAsync("active");

        Assert.NotEmpty(completed);
        Assert.NotEmpty(abandoned);
        Assert.All(completed.Concat(abandoned), pr =>
            Assert.True(pr.GetProperty("closedDate").GetDateTimeOffset() > pr.GetProperty("creationDate").GetDateTimeOffset()));
        Assert.Contains(active, pr => pr.GetProperty("isDraft").GetBoolean());
        Assert.Contains(active, pr => pr.GetProperty("mergeStatus").GetString() == "conflicts");
        Assert.Contains(active, pr => pr.GetProperty("creationDate").GetDateTimeOffset() < Engine.Current.Now.AddDays(-30));
        Assert.Contains(completed, pr => pr.GetProperty("reviewers").EnumerateArray().Any(reviewer => reviewer.GetProperty("vote").GetInt32() == 10));
        var all = await AllAsync("all");
        Assert.Equal(completed.Count + abandoned.Count + active.Count, all.Count);
    }

    [Fact]
    public async Task Paging_by_top_and_skip_covers_every_pull_request_once()
    {
        var all = await AllAsync("all");
        var whole = await PullRequestsAsync("?searchCriteria.status=all&$top=100000");

        Assert.Equal(whole.Select(pr => pr.GetProperty("pullRequestId").GetInt32()), all.Select(pr => pr.GetProperty("pullRequestId").GetInt32()));
        Assert.Equal(all.Count, all.Select(pr => pr.GetProperty("pullRequestId").GetInt32()).Distinct().Count());
    }

    [Fact]
    public async Task A_pull_request_reads_the_same_until_time_moves_and_then_may_close_but_never_reopens()
    {
        var before = (await AllAsync("all")).ToDictionary(pr => pr.GetProperty("pullRequestId").GetInt32(), pr => pr.GetRawText());
        Assert.Equal(before, (await AllAsync("all")).ToDictionary(pr => pr.GetProperty("pullRequestId").GetInt32(), pr => pr.GetRawText()));

        Engine.Advance(TimeSpan.FromHours(6));

        var after = (await AllAsync("all")).ToDictionary(pr => pr.GetProperty("pullRequestId").GetInt32(), pr => pr);
        Assert.True(after.Count > before.Count);
        foreach (var (id, text) in before)
        {
            var old = JsonDocument.Parse(text).RootElement;
            if (old.GetProperty("status").GetString() != "active" && after.TryGetValue(id, out var now))
            {
                Assert.Equal(old.GetProperty("status").GetString(), now.GetProperty("status").GetString());
            }
        }
        Assert.Contains(before, pair => JsonDocument.Parse(pair.Value).RootElement.GetProperty("status").GetString() == "active"
            && after.TryGetValue(pair.Key, out var now) && now.GetProperty("status").GetString() != "active");
    }

    [Fact]
    public async Task A_pull_request_is_read_by_id_as_it_shows_in_the_list_and_an_unknown_id_is_404()
    {
        var listed = (await AllAsync("all")).First(pr => pr.GetProperty("status").GetString() == "completed");
        var id = listed.GetProperty("pullRequestId").GetInt32();

        var single = await GetJsonAsync($"{PullRequests}/{id}");
        using var unknown = await GetAsync($"{PullRequests}/999999");
        using var otherProject = await GetAsync($"/DefaultCollection/Payments/_apis/git/pullrequests/{id}");

        Assert.Equal(listed.GetRawText(), single.GetRawText());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherProject.StatusCode);
    }

    [Theory]
    [InlineData("?searchCriteria.status=merged")]
    [InlineData("?$top=-1")]
    [InlineData("?$skip=x")]
    public async Task Bad_parameters_are_a_400(string query)
    {
        using var response = await GetAsync(PullRequests + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public void A_collection_without_pull_requests_per_hour_opens_none_and_the_setting_must_not_be_negative()
    {
        LoadScenario(json => json["collections"]![0]!["pullRequestsPerHour"] = 0);
        Assert.Empty(PullRequestCatalog.AsOf(Engine.Current, Engine.Current.Collections[0]));

        Assert.ThrowsAny<Exception>(() => LoadScenario(json => json["collections"]![0]!["pullRequestsPerHour"] = -1));
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var pullRequests = await AllAsync("all");
        var repositories = Values(await GetJsonAsync(Repositories));
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["GitPullRequest"] = [.. pullRequests],
            ["GitRepository"] = [.. repositories, .. pullRequests.Select(pr => pr.GetProperty("repository"))],
            ["IdentityRefWithVote"] = [.. pullRequests.SelectMany(pr => pr.GetProperty("reviewers").EnumerateArray())],
            ["IdentityRef"] = [.. pullRequests.Select(pr => pr.GetProperty("createdBy"))],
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
}
