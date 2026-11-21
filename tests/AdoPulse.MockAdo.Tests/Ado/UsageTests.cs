using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Simulation;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-050: who did what, as the usage collector reads it: a work item's last changer (System.ChangedBy), a build's
/// requestedFor, a pull request's createdBy, and Pushes - List (api-version 7.0) with pushedBy; one identity per person.
/// </summary>
[Trait("Category", "Integration")]
public sealed class UsageTests : WorkItemApiTestBase
{
    private const string Project = "/DefaultCollection/Platform/_apis";

    private async Task<JsonElement[]> PushesAsync(string repository, string query = "") =>
        Values(await GetJsonAsync($"{Project}/git/repositories/{Uri.EscapeDataString(repository)}/pushes{query}"));

    private async Task<string> FirstRepositoryAsync() =>
        Values(await GetJsonAsync($"{Project}/git/repositories"))[0].GetProperty("id").GetString()!;

    [Fact]
    public async Task A_work_item_asked_for_ChangedBy_carries_its_last_changer_as_an_identity()
    {
        var item = Store.Items.First(candidate => candidate.ProjectName == "Platform" && candidate.Rev > 1);
        var changer = Store.Users[item.Revisions[^1].UserIndex];

        var fields = Assert.Single(Values(await GetJsonAsync($"{Collection}/wit/workitems?ids={item.Id}&fields=System.ChangedBy,System.ChangedDate")))
            .GetProperty("fields");

        var changedBy = fields.GetProperty("System.ChangedBy");
        Assert.Equal((changer.Id.ToString(), changer.DisplayName, changer.UniqueName),
            (changedBy.GetProperty("id").GetString(), changedBy.GetProperty("displayName").GetString(), changedBy.GetProperty("uniqueName").GetString()));
        Assert.EndsWith($"/_apis/Identities/{changer.Id}", changedBy.GetProperty("url").GetString(), StringComparison.Ordinal);
        Assert.Equal(item.ChangedDate, Date(fields.GetProperty("System.ChangedDate")));
        var updates = Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates"));
        Assert.Equal(changer.Id.ToString(), updates[^1].GetProperty("revisedBy").GetProperty("id").GetString());
    }

    [Fact]
    public async Task A_person_has_one_identity_in_work_items_builds_pull_requests_and_pushes()
    {
        var seen = new List<JsonElement>();
        foreach (var item in Store.Items.Where(candidate => candidate.ProjectName == "Platform").Take(30))
        {
            seen.AddRange(Values(await GetJsonAsync($"{Collection}/wit/workItems/{item.Id}/updates")).Select(update => update.GetProperty("revisedBy")));
        }
        seen.AddRange(Values(await GetJsonAsync($"{Project}/build/builds?$top=200")).Select(build => build.GetProperty("requestedFor")));
        seen.AddRange(Values(await GetJsonAsync($"{Project}/git/pullrequests?searchCriteria.status=all&$top=200")).Select(pr => pr.GetProperty("createdBy")));
        seen.AddRange((await PushesAsync(await FirstRepositoryAsync(), "?$top=200")).Select(push => push.GetProperty("pushedBy")));

        var byAccount = seen.GroupBy(identity => identity.GetProperty("uniqueName").GetString()).ToList();
        Assert.True(byAccount.Count >= 5);
        Assert.All(byAccount, account =>
        {
            Assert.Single(account.Select(identity => identity.GetProperty("id").GetString()).Distinct());
            Assert.Single(account.Select(identity => identity.GetProperty("displayName").GetString()).Distinct());
        });
    }

    [Fact]
    public async Task Pushes_come_newest_first_with_who_pushed_when_into_which_repository()
    {
        var repository = await FirstRepositoryAsync();

        var pushes = await PushesAsync(repository, "?$top=1000");

        Assert.NotEmpty(pushes);
        var dates = pushes.Select(push => Date(push.GetProperty("date"))).ToList();
        Assert.Equal(dates.OrderByDescending(date => date), dates);
        Assert.True(dates[0] <= Engine.Current.Now);
        var ids = pushes.Select(push => push.GetProperty("pushId").GetInt32()).ToList();
        Assert.Equal(ids.OrderByDescending(id => id), ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(pushes, push =>
        {
            Assert.Equal(repository, push.GetProperty("repository").GetProperty("id").GetString());
            Assert.StartsWith("Mock User ", push.GetProperty("pushedBy").GetProperty("displayName").GetString(), StringComparison.Ordinal);
            Assert.EndsWith($"/pushes/{push.GetProperty("pushId").GetInt32()}", push.GetProperty("url").GetString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Pushes_filter_on_from_and_to_dates_page_and_find_a_repository_by_name()
    {
        var repository = await FirstRepositoryAsync();
        var since = Engine.Current.Now.AddDays(-2);
        var until = Engine.Current.Now.AddDays(-1);

        var recent = await PushesAsync(repository, $"?searchCriteria.fromDate={Uri.EscapeDataString(since.ToString("O"))}&searchCriteria.toDate={Uri.EscapeDataString(until.ToString("O"))}&$top=1000");
        var all = await PushesAsync(repository, "?$top=1000");
        var second = await PushesAsync(repository, "?$top=1&$skip=1");
        var byName = await PushesAsync("Platform", "?$top=1000");

        Assert.NotEmpty(recent);
        Assert.All(recent, push => Assert.InRange(Date(push.GetProperty("date")), since, until));
        Assert.Equal(all.Count(push => Date(push.GetProperty("date")) >= since && Date(push.GetProperty("date")) <= until), recent.Length);
        Assert.Equal(all[1].GetProperty("pushId").GetInt32(), Assert.Single(second).GetProperty("pushId").GetInt32());
        Assert.Equal(all.Length, byName.Length);
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", "", HttpStatusCode.NotFound)]
    [InlineData("NoSuchRepository", "", HttpStatusCode.NotFound)]
    [InlineData("Platform", "?searchCriteria.fromDate=yesterday", HttpStatusCode.BadRequest)]
    [InlineData("Platform", "?$top=-1", HttpStatusCode.BadRequest)]
    public async Task A_bad_repository_or_parameter_is_an_ado_error(string repository, string query, HttpStatusCode status)
    {
        using var response = await GetAsync($"{Project}/git/repositories/{repository}/pushes{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, status);
    }

    [Fact]
    public async Task No_pushes_when_the_scenario_turns_them_off_and_a_negative_rate_is_refused()
    {
        LoadScenario(json => json["collections"]![0]!["pushesPerHour"] = 0);

        Assert.Empty(await PushesAsync(await FirstRepositoryAsync(), "?$top=1000"));
        Assert.ThrowsAny<Exception>(() => LoadScenario(json => json["collections"]![0]!["pushesPerHour"] = -1));
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var pushes = await PushesAsync(await FirstRepositoryAsync(), "?$top=200");
        var builds = Values(await GetJsonAsync($"{Project}/build/builds?$top=50"));
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["GitPush"] = [.. pushes],
            ["IdentityRef"] = [.. pushes.Select(push => push.GetProperty("pushedBy")), .. builds.Select(build => build.GetProperty("requestedFor"))],
        };

        var violations = samples.SelectMany(sample => sample.Value.SelectMany(item => checker.Check(item, sample.Key)))
            .Concat(builds.SelectMany(build => checker.Check(build, "Build")))
            .ToList();
        var emitted = samples.SelectMany(sample => sample.Value.SelectMany(item => item.EnumerateObject().Select(property => $"{sample.Key}.{property.Name}"))).ToHashSet();
        var docs = File.ReadAllText(Path.Combine(ContractChecker.RepositoryRoot(), "docs/MOCK-ADO.md"));
        var openQuestions = docs[docs.IndexOf("## Open questions", StringComparison.Ordinal)..];
        var unlisted = checker.PropertiesOf("GitPush").Select(property => $"GitPush.{property}")
            .Where(field => !emitted.Contains(field) && !openQuestions.Contains($"`{field}`", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
        Assert.Empty(unlisted);
    }
}
