using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using AdoPulse.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class RoleTests : IDisposable
{
    private readonly TestApi _api = new();

    public void Dispose() => _api.Dispose();

    private sealed record Me(string Name, string[] Roles);

    [Theory]
    [InlineData("CONTOSO\\AdoPulse-Admins", new[] { "Viewer", "Operator", "Admin" })]
    [InlineData("CONTOSO\\AdoPulse-Operators", new[] { "Viewer", "Operator" })]
    [InlineData("CONTOSO\\AdoPulse-Viewers", new[] { "Viewer" })]
    [InlineData("contoso\\adopulse-viewers", new[] { "Viewer" })]
    [InlineData("S-1-5-21-1000-1000-1000-5000", new[] { "Viewer", "Operator", "Admin" })]
    public async Task Configured_groups_map_to_roles_with_the_hierarchy(string group, string[] expected)
    {
        using var client = _api.Factory.CreateClientAs("alice", group);

        var me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal("alice", me!.Name);
        Assert.Equal(expected, me.Roles);
    }

    [Fact]
    public async Task Membership_in_several_groups_gives_the_union_of_roles()
    {
        using var client = _api.Factory.CreateClientAs("bob", "CONTOSO\\AdoPulse-Viewers", "CONTOSO\\AdoPulse-Operators");

        var me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(["Viewer", "Operator"], me!.Roles);
    }

    [Fact]
    public async Task A_signed_in_user_in_no_mapped_group_gets_403()
    {
        using var client = _api.Factory.CreateClientAs("mallory", "CONTOSO\\Domain Users");

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("CONTOSO\\AdoPulse-Viewers", true, false, false)]
    [InlineData("CONTOSO\\AdoPulse-Operators", true, true, false)]
    [InlineData("CONTOSO\\AdoPulse-Admins", true, true, true)]
    [InlineData("CONTOSO\\Domain Users", false, false, false)]
    public async Task Policies_follow_the_role_hierarchy(string group, bool viewer, bool operatorRole, bool admin)
    {
        var principal = await SignInAsync(group);
        var authorization = _api.Factory.Services.GetRequiredService<IAuthorizationService>();

        Assert.Equal(viewer, (await authorization.AuthorizeAsync(principal, AppPolicies.Viewer)).Succeeded);
        Assert.Equal(operatorRole, (await authorization.AuthorizeAsync(principal, AppPolicies.Operator)).Succeeded);
        Assert.Equal(admin, (await authorization.AuthorizeAsync(principal, AppPolicies.Admin)).Succeeded);
    }

    [Fact]
    public async Task Role_claims_cannot_be_injected_through_the_sign_in()
    {
        // A group literally named like an app role grants nothing unless it is configured.
        using var client = _api.Factory.CreateClientAs("eve", "Admin", AppRoles.ClaimType);

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<ClaimsPrincipal> SignInAsync(string group)
    {
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "probe"), new Claim(ClaimTypes.Role, group)], "Test");
        var transformation = _api.Factory.Services.GetRequiredService<IClaimsTransformation>();
        return await transformation.TransformAsync(new ClaimsPrincipal(identity));
    }
}
