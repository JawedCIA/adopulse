using System.Net;
using System.Text.Json;
using AdoPulse.MockAdo.Tests.Contract;

namespace AdoPulse.MockAdo.Tests.Ado;

/// <summary>
/// F-052: Identities - Read Identities (api-version 7.0) with its search filters and membership options, and Teams -
/// Get Teams and Get Team Members: each project's groups, AD groups holding mock users, nesting, and teams.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AccessTests : AdoApiTestBase
{
    private const string Identities = "/DefaultCollection/_apis/identities";
    private const string TeamFoundation = "Microsoft.TeamFoundation.Identity;";
    private static readonly string[] _definitions = ["Identity", "WebApiTeam", "TeamMember"];

    private async Task<JsonElement[]> ReadAsync(string query) => Values(await GetJsonAsync($"{Identities}?{query}"));

    private static string Property(JsonElement identity, string name) =>
        identity.GetProperty("properties").GetProperty(name).GetProperty("$value").GetString()!;

    private async Task<JsonElement> GroupAsync(string name, string membership = "None") =>
        Assert.Single(await ReadAsync($"searchFilter=LocalGroupName&filterValue={Uri.EscapeDataString(name)}&queryMembership={membership}"));

    private async Task<List<string>> NamesAsync(IEnumerable<JsonElement> descriptors)
    {
        var list = descriptors.Select(descriptor => descriptor.GetString()!).ToList();
        if (list.Count == 0)
        {
            return [];
        }
        var resolved = await ReadAsync($"descriptors={Uri.EscapeDataString(string.Join(',', list))}");
        return [.. resolved.Select(identity => identity.GetProperty("providerDisplayName").GetString()!).Order()];
    }

    [Fact]
    public async Task A_projects_group_is_found_by_its_full_name_and_looks_like_learns_sample_group()
    {
        var group = await GroupAsync(@"[Platform]\Contributors");

        Assert.StartsWith(TeamFoundation, group.GetProperty("descriptor").GetString(), StringComparison.Ordinal);
        Assert.True(group.GetProperty("isContainer").GetBoolean());
        Assert.True(group.GetProperty("isActive").GetBoolean());
        Assert.Equal((@"[Platform]\Contributors", "Group", "Contributors", "Platform"), (group.GetProperty("providerDisplayName").GetString(),
            Property(group, "SchemaClassName"), Property(group, "Account"), Property(group, "ScopeName")));
        Assert.Empty(group.GetProperty("members").EnumerateArray());
    }

    [Fact]
    public async Task Direct_members_of_contributors_are_an_ad_group_and_the_team_and_expanded_reaches_every_person()
    {
        var direct = await GroupAsync(@"[Platform]\Contributors", "Direct");
        var expanded = await GroupAsync(@"[Platform]\Contributors", "ExpandedDown");

        Assert.Equal([@"[Platform]\Platform Team", @"MOCK\App-Devs"], await NamesAsync(direct.GetProperty("members").EnumerateArray()));
        Assert.Equal(direct.GetProperty("members").GetArrayLength(), direct.GetProperty("memberIds").GetArrayLength());
        var everyone = await NamesAsync(expanded.GetProperty("members").EnumerateArray());
        // App-Devs holds users 1 to 6 and the Leads group (users 10 to 12); the team holds two users.
        Assert.Contains(@"MOCK\Leads", everyone);
        Assert.Contains("Mock User 01", everyone);
        Assert.Contains("Mock User 12", everyone);
        Assert.DoesNotContain("Mock User 08", everyone);
        Assert.Empty(expanded.GetProperty("memberOf").EnumerateArray());
    }

    [Fact]
    public async Task An_ad_group_is_a_container_whose_descriptor_is_not_an_azure_devops_group()
    {
        var group = Assert.Single(await ReadAsync(@"searchFilter=AccountName&filterValue=MOCK\App-Devs&queryMembership=Direct"));

        Assert.True(group.GetProperty("isContainer").GetBoolean());
        Assert.False(group.GetProperty("descriptor").GetString()!.StartsWith(TeamFoundation, StringComparison.Ordinal));
        Assert.Equal(("Group", "App-Devs", "MOCK"), (Property(group, "SchemaClassName"), Property(group, "Account"), Property(group, "Domain")));
        Assert.Contains(@"[Platform]\Contributors", await NamesAsync(group.GetProperty("memberOf").EnumerateArray()));
    }

    [Fact]
    public async Task Expanded_up_shows_every_group_a_person_belongs_to_through_nesting()
    {
        var person = Assert.Single(await ReadAsync(@"searchFilter=AccountName&filterValue=MOCK\user10&queryMembership=ExpandedUp"));

        Assert.False(person.TryGetProperty("isContainer", out var container) && container.GetBoolean());
        var groups = await NamesAsync(person.GetProperty("memberOf").EnumerateArray());
        Assert.Contains(@"MOCK\Leads", groups);
        Assert.Contains(@"MOCK\App-Devs", groups);
        Assert.Contains(@"[Platform]\Contributors", groups);
        Assert.Contains(@"[Platform]\Project Administrators", groups);
        Assert.Empty(person.GetProperty("members").EnumerateArray());
    }

    [Theory]
    [InlineData("General", "Mock User 03")]
    [InlineData("General", @"MOCK\user03")]
    [InlineData("DisplayName", "Mock User 03")]
    [InlineData("AccountName", @"mock\USER03")]
    [InlineData("MailAddress", "user03@mock.example")]
    public async Task A_person_is_found_by_each_search_filter(string filter, string value)
    {
        var person = Assert.Single(await ReadAsync($"searchFilter={filter}&filterValue={Uri.EscapeDataString(value)}"));

        Assert.Equal(("Mock User 03", "user03", "MOCK", "User"), (person.GetProperty("providerDisplayName").GetString(),
            Property(person, "Account"), Property(person, "Domain"), Property(person, "SchemaClassName")));
    }

    [Fact]
    public async Task A_general_search_matches_part_of_an_account()
    {
        var people = await ReadAsync(@"searchFilter=General&filterValue=MOCK\user0");

        Assert.Equal(9, people.Length);
        Assert.All(people, person => Assert.StartsWith("Mock User 0", person.GetProperty("providerDisplayName").GetString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task Local_group_names_search_only_azure_devops_groups()
    {
        var everyContributors = await ReadAsync("searchFilter=LocalGroupName&filterValue=Contributors");
        var noAdGroup = await ReadAsync("searchFilter=LocalGroupName&filterValue=App-Devs");

        Assert.Equal(3, everyContributors.Length);
        Assert.All(everyContributors, group => Assert.StartsWith(TeamFoundation, group.GetProperty("descriptor").GetString(), StringComparison.Ordinal));
        Assert.Empty(noAdGroup);
    }

    [Fact]
    public async Task Descriptors_and_ids_resolve_in_the_order_asked_and_unknown_ones_are_left_out()
    {
        var readers = await GroupAsync(@"[Platform]\Readers");
        var admins = await GroupAsync(@"[Platform]\Project Administrators");

        var byDescriptor = await ReadAsync($"descriptors={Uri.EscapeDataString($"{admins.GetProperty("descriptor").GetString()},{TeamFoundation}S-1-9-0,{readers.GetProperty("descriptor").GetString()}")}");
        var byId = await ReadAsync($"identityIds={readers.GetProperty("id").GetString()},{Guid.NewGuid()}");

        Assert.Equal([@"[Platform]\Project Administrators", @"[Platform]\Readers"], byDescriptor.Select(identity => identity.GetProperty("providerDisplayName").GetString()));
        Assert.Equal(@"[Platform]\Readers", Assert.Single(byId).GetProperty("providerDisplayName").GetString());
    }

    [Fact]
    public async Task Project_valid_users_lists_the_projects_groups_custom_ones_included()
    {
        var everyone = await GroupAsync(@"[Platform]\Project Valid Users", "Direct");

        var groups = await NamesAsync(everyone.GetProperty("members").EnumerateArray());

        Assert.Equal(
            [@"[Platform]\Build Administrators", @"[Platform]\Contributors", @"[Platform]\Platform Team", @"[Platform]\Project Administrators",
             @"[Platform]\Readers", @"[Platform]\Release Approvers"],
            groups);
        Assert.Equal("EveryoneApplicationGroup", Property(everyone, "SpecialType"));
    }

    [Fact]
    public async Task Teams_and_their_members_with_the_team_admin()
    {
        var teams = Values(await GetJsonAsync("/DefaultCollection/_apis/projects/Platform/teams"));
        var team = Assert.Single(teams);
        var members = Values(await GetJsonAsync($"/DefaultCollection/_apis/projects/Platform/teams/{team.GetProperty("id").GetString()}/members"));
        var byName = Values(await GetJsonAsync("/DefaultCollection/_apis/projects/Platform/teams/Platform%20Team/members"));

        Assert.Equal(("Platform Team", "Platform"), (team.GetProperty("name").GetString(), team.GetProperty("projectName").GetString()));
        Assert.Equal(2, members.Length);
        Assert.Single(members, member => member.GetProperty("isTeamAdmin").GetBoolean());
        Assert.All(members, member => Assert.StartsWith("Mock User ", member.GetProperty("identity").GetProperty("displayName").GetString(), StringComparison.Ordinal));
        Assert.Equal(members.Length, byName.Length);
        var group = await GroupAsync(@"[Platform]\Platform Team");
        Assert.Equal(group.GetProperty("id").GetString(), team.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("searchFilter=Sideways&filterValue=x")]
    [InlineData("searchFilter=General")]
    [InlineData("searchFilter=General&filterValue=x&queryMembership=Sideways")]
    [InlineData("identityIds=not-a-guid")]
    [InlineData("")]
    public async Task Bad_parameters_are_ado_400(string query)
    {
        using var response = await GetAsync($"{Identities}?{query}");

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("/DefaultCollection/_apis/projects/NoSuchProject/teams")]
    [InlineData("/DefaultCollection/_apis/projects/Platform/teams/NoSuchTeam/members")]
    public async Task An_unknown_project_or_team_is_ado_404(string url)
    {
        using var response = await GetAsync(url);

        await AdoErrorAssert.IsAdoErrorAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Responses_match_the_learn_definitions_and_fields_left_out_are_open_questions()
    {
        var checker = new ContractChecker();
        var identities = (await ReadAsync(@"searchFilter=General&filterValue=Platform&queryMembership=Direct"))
            .Concat(await ReadAsync(@"searchFilter=AccountName&filterValue=MOCK\user01")).ToList();
        var teams = Values(await GetJsonAsync("/DefaultCollection/_apis/projects/Platform/teams"));
        var members = Values(await GetJsonAsync($"/DefaultCollection/_apis/projects/Platform/teams/{teams[0].GetProperty("id").GetString()}/members"));
        var samples = new Dictionary<string, List<JsonElement>>
        {
            ["Identity"] = [.. identities],
            ["WebApiTeam"] = [.. teams],
            ["TeamMember"] = [.. members],
            ["IdentityRef"] = [.. members.Select(member => member.GetProperty("identity"))],
        };

        Assert.True(identities.Count > 3);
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
