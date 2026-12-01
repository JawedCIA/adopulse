using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-076: Commits - Get Commits (api-version 7.0), as the inventory job reads it: a repository's commits newest
/// first, filtered by searchCriteria.fromDate and limited by searchCriteria.$top, in Learn's GitCommitRef shape.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CommitsTests : WorkItemApiTestBase
{
    private const string Project = "/DefaultCollection/Platform/_apis";

    private async Task<JsonElement[]> CommitsAsync(string repository, string query = "") =>
        Values(await GetJsonAsync($"{Project}/git/repositories/{Uri.EscapeDataString(repository)}/commits{query}"));

    private async Task<string> FirstRepositoryAsync() =>
        Values(await GetJsonAsync($"{Project}/git/repositories"))[0].GetProperty("id").GetString()!;

    [Fact]
    public async Task Commits_come_newest_first_one_per_push_by_the_pushing_user()
    {
        var repository = await FirstRepositoryAsync();

        var commits = await CommitsAsync(repository, "?searchCriteria.$top=1000");
        var pushes = Values(await GetJsonAsync($"{Project}/git/repositories/{repository}/pushes?$top=1000"));

        Assert.NotEmpty(commits);
        Assert.Equal(pushes.Length, commits.Length);
        var dates = commits.Select(commit => Date(commit.GetProperty("committer").GetProperty("date"))).ToList();
        Assert.Equal(dates.OrderByDescending(date => date), dates);
        Assert.All(commits, commit =>
        {
            Assert.Matches("^[0-9a-f]{40}$", commit.GetProperty("commitId").GetString());
            Assert.StartsWith("Mock User ", commit.GetProperty("author").GetProperty("name").GetString(), StringComparison.Ordinal);
            Assert.EndsWith("@mock.example", commit.GetProperty("author").GetProperty("email").GetString(), StringComparison.Ordinal);
        });
        Assert.Equal(commits.Select(commit => commit.GetProperty("commitId").GetString()).Distinct().Count(), commits.Length);
    }

    [Fact]
    public async Task Commits_filter_after_from_date_and_stop_at_top_with_or_without_the_prefix()
    {
        var repository = await FirstRepositoryAsync();
        var since = Engine.Current.Now.AddDays(-2);

        var recent = await CommitsAsync(repository, $"?searchCriteria.fromDate={Uri.EscapeDataString(since.ToString("O"))}&searchCriteria.$top=1000");
        var all = await CommitsAsync(repository, "?searchCriteria.$top=1000");
        var three = await CommitsAsync(repository, "?searchCriteria.$top=3");
        var unprefixed = await CommitsAsync(repository, "?$top=2&$skip=1");

        Assert.All(recent, commit => Assert.True(Date(commit.GetProperty("committer").GetProperty("date")) > since));
        Assert.Equal(all.Count(commit => Date(commit.GetProperty("committer").GetProperty("date")) > since), recent.Length);
        Assert.Equal(3, three.Length);
        Assert.Equal(all.Skip(1).Take(2).Select(commit => commit.GetProperty("commitId").GetString()),
            unprefixed.Select(commit => commit.GetProperty("commitId").GetString()));
    }

    [Theory]
    [InlineData("NoSuchRepository", "", HttpStatusCode.NotFound)]
    [InlineData("Platform", "?searchCriteria.fromDate=yesterday", HttpStatusCode.BadRequest)]
    [InlineData("Platform", "?searchCriteria.$top=-1", HttpStatusCode.BadRequest)]
    public async Task A_bad_repository_or_parameter_is_an_ado_error(string repository, string query, HttpStatusCode status)
    {
        using var response = await GetAsync($"{Project}/git/repositories/{repository}/commits{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, status);
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var commits = await CommitsAsync(await FirstRepositoryAsync(), "?searchCriteria.$top=200");

        var violations = commits.SelectMany(commit => checker.Check(commit, "GitCommitRef")).ToList();
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];
        var emitted = commits.SelectMany(commit => commit.EnumerateObject().Select(property => $"GitCommitRef.{property.Name}"))
            .Concat(commits.SelectMany(commit => commit.GetProperty("author").EnumerateObject().Select(property => $"GitUserDate.{property.Name}")))
            .ToHashSet();
        var unlisted = checker.PropertiesOf("GitCommitRef").Select(property => $"GitCommitRef.{property}")
            .Concat(checker.PropertiesOf("GitUserDate").Select(property => $"GitUserDate.{property}"))
            .Where(field => !emitted.Contains(field) && !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
        Assert.Empty(unlisted);
    }
}
