using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

namespace AdoPulse.Api.Tests.Security;

[Trait("Category", "Integration")]
public sealed class AuthModeTests
{
    private sealed record Me(string Name, string[] Roles);

    [Fact]
    public async Task Development_local_mode_signs_in_the_configured_dev_user()
    {
        using var api = new TestApi(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "DevelopmentLocal",
            ["Auth:DevelopmentUser:Name"] = "dev-user",
            ["Auth:DevelopmentUser:Roles:0"] = "Operator",
        }, environment: "Development", testSignIn: false);
        using var client = api.Factory.CreateClient();

        var me = await client.GetFromJsonAsync<Me>("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal("dev-user", me!.Name);
        Assert.Equal(["Viewer", "Operator"], me.Roles);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Development_local_mode_refuses_to_start_outside_development(string environment)
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["Auth:Mode"] = "DevelopmentLocal" }, environment, testSignIn: false);

        var error = Assert.Throws<OptionsValidationException>(() => api.Factory.CreateClient());

        Assert.Contains("DevelopmentLocal is only allowed in the Development environment", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Basic")]
    [InlineData("")]
    public void Unknown_or_missing_mode_fails_startup_with_a_specific_error(string mode)
    {
        using var api = new TestApi(new Dictionary<string, string?> { ["Auth:Mode"] = mode }, testSignIn: false);

        var error = Assert.Throws<OptionsValidationException>(() => api.Factory.CreateClient());

        Assert.Contains("Auth:Mode", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Development_user_roles_must_be_known_roles()
    {
        using var api = new TestApi(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "DevelopmentLocal",
            ["Auth:DevelopmentUser:Roles:0"] = "Superuser",
        }, environment: "Development", testSignIn: false);

        var error = Assert.Throws<OptionsValidationException>(() => api.Factory.CreateClient());

        Assert.Contains("Auth:DevelopmentUser:Roles", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Negotiate_mode_challenges_unauthenticated_requests()
    {
        using var api = new TestApi(testSignIn: false);
        using var client = api.Factory.CreateClient();

        using var response = await client.GetAsync("/api/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Negotiate");
    }
}
