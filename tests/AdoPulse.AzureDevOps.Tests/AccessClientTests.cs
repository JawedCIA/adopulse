using System.Net;
using AdoPulse.AzureDevOps.Dtos;
using AdoPulse.AzureDevOps.Tests.Support;

namespace AdoPulse.AzureDevOps.Tests;

/// <summary>F-052: Identities - Read Identities and Teams, as the Access page reads them.</summary>
public sealed class AccessClientTests(MockAdoServer mock) : IClassFixture<MockAdoServer>
{
    private static readonly Uri _base = new("https://ado.example.local/tfs/");

    private static AdoClient Fake(FakeAdo fake) =>
        AdoClient.Create(new AdoConnection { BaseUrl = _base, AuthMode = AdoAuthMode.Pat, Secret = "x" }, transport: fake,
            hooks: new AdoClientHooks { Delay = (_, _) => Task.CompletedTask });

    [Fact]
    public async Task A_search_sends_the_filter_value_and_membership_escaped()
    {
        var fake = new FakeAdo(() => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = Fake(fake);

        await client.ReadIdentitiesAsync("Default Collection", IdentitySearch.LocalGroupName, @"[Payments & Co]\Contributors", IdentityMembership.Direct, TestContext.Current.CancellationToken);

        var uri = Assert.Single(fake.Requests).RequestUri!;
        Assert.Equal("/tfs/Default%20Collection/_apis/identities", uri.AbsolutePath);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        Assert.Equal(("LocalGroupName", @"[Payments & Co]\Contributors", "Direct"), (query["searchFilter"], query["filterValue"], query["queryMembership"]));
    }

    [Fact]
    public async Task Descriptors_and_members_are_read_as_strings_or_as_objects()
    {
        var fake = new FakeAdo(() => FakeAdo.Json(
            "{\"count\":1,\"value\":[{\"id\":\"7c86b535-818b-423f-b0fd-19a2e9f32710\",\"descriptor\":{\"identityType\":\"Microsoft.TeamFoundation.Identity\",\"identifier\":\"S-1-9-1\"}," +
            "\"providerDisplayName\":\"[Platform]\\\\Contributors\",\"isContainer\":true,\"members\":[\"System.Security.Principal.WindowsIdentity;S-1-5-21-1\"," +
            "{\"identityType\":\"Microsoft.TeamFoundation.Identity\",\"identifier\":\"S-1-9-2\"}],\"memberOf\":[]," +
            "\"properties\":{\"Account\":{\"$type\":\"System.String\",\"$value\":\"Contributors\"},\"ScopeName\":{\"$type\":\"System.String\",\"$value\":\"Platform\"}}}]}"));
        using var client = Fake(fake);

        var identity = Assert.Single(await client.ReadIdentitiesByDescriptorsAsync("DefaultCollection", ["Microsoft.TeamFoundation.Identity;S-1-9-1"],
            IdentityMembership.Direct, TestContext.Current.CancellationToken));

        Assert.Equal("Microsoft.TeamFoundation.Identity;S-1-9-1", identity.Descriptor);
        Assert.Equal(["System.Security.Principal.WindowsIdentity;S-1-5-21-1", "Microsoft.TeamFoundation.Identity;S-1-9-2"], identity.Members);
        Assert.Equal((IdentityKind.AzureDevOpsGroup, "Contributors", "Platform"), (identity.Kind, identity.Property("Account"), identity.Property("ScopeName")));
    }

    [Theory]
    [InlineData("Microsoft.TeamFoundation.Identity;S-1-9-1", true, IdentityKind.AzureDevOpsGroup)]
    [InlineData("System.Security.Principal.WindowsIdentity;S-1-5-21-1", true, IdentityKind.AdGroup)]
    [InlineData("System.Security.Principal.WindowsIdentity;S-1-5-21-2", false, IdentityKind.User)]
    [InlineData(@"Microsoft.IdentityModel.Claims.ClaimsIdentity;x\y", false, IdentityKind.User)]
    public void A_kind_comes_from_being_a_container_and_the_descriptor(string descriptor, bool container, IdentityKind kind)
    {
        Assert.Equal(kind, new Identity { Descriptor = descriptor, IsContainer = container }.Kind);
    }

    [Fact]
    public async Task Many_descriptors_are_read_in_batches()
    {
        var fake = new FakeAdo(() => FakeAdo.Json("{\"count\":0,\"value\":[]}"));
        using var client = Fake(fake);

        await client.ReadIdentitiesByDescriptorsAsync("DefaultCollection", [.. Enumerable.Range(1, 120).Select(n => $"Microsoft.TeamFoundation.Identity;S-1-9-{n}")],
            IdentityMembership.None, TestContext.Current.CancellationToken);

        Assert.Equal(3, fake.Requests.Count);
        Assert.All(fake.Requests, request => Assert.True(System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query)["descriptors"]!.Split(',').Length <= 50));
    }

    [Fact]
    public async Task An_account_without_permission_to_read_identities_is_forbidden()
    {
        using var client = Fake(new FakeAdo(() => FakeAdo.Status(HttpStatusCode.Forbidden)));

        var error = await Assert.ThrowsAsync<AdoException>(() =>
            client.ReadIdentitiesAsync("DefaultCollection", IdentitySearch.General, "anyone", IdentityMembership.None, TestContext.Current.CancellationToken));

        Assert.Equal(AdoErrorKind.Forbidden, error.Kind);
    }

    [Fact]
    public async Task The_mock_gives_a_projects_group_its_members_and_its_team()
    {
        using var client = AdoClient.Create(mock.Connection());
        var token = TestContext.Current.CancellationToken;

        var contributors = Assert.Single(await client.ReadIdentitiesAsync(MockAdoServer.Collection, IdentitySearch.LocalGroupName,
            @"[Platform]\Contributors", IdentityMembership.Direct, token));
        var members = await client.ReadIdentitiesByDescriptorsAsync(MockAdoServer.Collection, contributors.Members, IdentityMembership.None, token);
        var team = Assert.Single(await client.GetTeamsAsync(MockAdoServer.Collection, "Platform", token));
        var teamMembers = await client.GetTeamMembersAsync(MockAdoServer.Collection, "Platform", team.Id, token);

        Assert.Equal(IdentityKind.AzureDevOpsGroup, contributors.Kind);
        Assert.Contains(members, member => member.Kind == IdentityKind.AdGroup && member.ProviderDisplayName == @"MOCK\App-Devs");
        Assert.Equal("Platform Team", team.Name);
        Assert.Equal(2, teamMembers.Count);
        Assert.Single(teamMembers, member => member.IsTeamAdmin);
        Assert.All(teamMembers, member => Assert.False(string.IsNullOrEmpty(member.Identity?.Id)));
    }
}
